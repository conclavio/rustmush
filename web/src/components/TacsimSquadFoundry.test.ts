// @vitest-environment jsdom
// The relay foundry and the relief cruiser, in the Squad window on their feed (doc 53 unit CL.59), against the server's
// own samples.
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import type { RoomView } from "$lib/proto";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Row = Record<string, unknown>;

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
});
afterEach(() => vi.useRealTimers());

const pass = async () => {
  await tick();
  vi.advanceTimersByTime(ANSWERED_MS);
  await tick();
};
const buttons = (name: string) => screen.queryAllByRole<HTMLButtonElement>("button", { name });
const press = async (name: string, at = 0) => {
  await fireEvent.click(buttons(name)[at]!);
  await pass();
};
const network = () => server.frames["port.network"]!;
const foundry = () => network()["relay_foundry"] as Row;
const fleet = () => network()["relay_fleet"] as Row;
/** The player is an official who stands at the foundry, owns three pairs and commands the cruiser. */
const official = () => {
  const seen = sample("port_network_foundry.json");
  Object.assign(network(), { relay_foundry: seen["relay_foundry"], relay_fleet: seen["relay_fleet"] });
};
/** The halves of those pairs, in the order of the list. */
const HALVES = (sample("port_network_foundry.json")["relay_foundry"] as { pairs: { rows: { halves: Row[] }[] } }).pairs.rows.flatMap((pair) =>
  pair.halves.map((half) => half["id"]),
);
const open = async () => {
  server.app.tacsim.openModal("squad");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: /^Relay Net/ }));
  await pass();
  expect(server.commands).toEqual([]);
  server.asked.length = 0;
};
const squad = () => screen.getByRole("dialog", { name: "Squad and Captain's Log Desk" }).textContent!.replace(/\s+/g, " ");
const ASKS = { feed: "port.network", params: { sections: ["relay_foundry", "relay_fleet"] } };

it("shows no count and no zero to a player who is no official", async () => {
  await open();
  expect(squad()).toContain("Lunar entanglement foundry in service");
  expect(squad()).toContain("You have no relay pair.");
  expect(squad()).toContain("You see no installed relay half here.");
  expect(squad()).not.toMatch(/Blanks|Pairs made|starting blanks/);
  for (const name of ["Issue Stock", "Collect", "Load", "Unload", "Discover", "Refit"]) expect(buttons(name), name).toEqual([]);
  // What they may not do for the cruiser says why.
  expect(squad()).toContain("Fund Fleet: Fleet treasury authority required");
  expect(buttons("Fund Fleet")[0]!.disabled).toBe(true);
});

it("gives Collect to the owner of a pair, and none to an official who owns none", async () => {
  official();
  await open();
  await press("Collect");
  expect(server.commands).toEqual(["+relaypair/collect wo#00000000000000d1"]);
  expect(server.asked).toEqual([ASKS]);
  foundry()["pairs"] = { rows: [], total: 0, truncated: false, record_unreadable: false };
  server.change("port.network/relay_foundry");
  await pass();
  expect(squad()).toContain("Blanks: 0 received, 8 of 13 issued.");
  expect(buttons("Collect")).toEqual([]);
});

it("discovers from one end of a pair on the second press, and says nothing about the other", async () => {
  foundry()["mounts_here"] = (sample("port_network_foundry.json")["relay_foundry"] as Row)["mounts_here"];
  await open();
  expect(squad()).toContain("Relay pair 00000000000000d2 half 1 (5 tonnes) installed here Discover files what you see here as intelligence.");
  expect(squad()).not.toMatch(/half 2|other half/);
  expect(squad()).not.toContain(HALVES[1]);
  expect(squad()).toContain("The first discovery of a pair also puts it in the public chronicle for good, with your name, and advances the Concord's campaign against private pairs.");
  await press("Discover");
  expect(server.commands).toEqual([]);
  expect(squad()).toContain(`Press again to send: puts this pair in the public chronicle for good, with your name +relaypair/discover ${HALVES[0]}`);
  await press("Confirm Discover");
  expect(server.commands).toEqual([`+relaypair/discover ${HALVES[0]}`]);
});

it("loads the half that the row names", async () => {
  official();
  await open();
  await press("Load", 1);
  expect(server.commands).toEqual([`+relaypair/load ${HALVES[2]}`]);
});

it("asks twice before each act that spends or ends, and sends it once", async () => {
  official();
  Object.assign(fleet(), { can_consent: true, can_remove: true });
  Object.assign(foundry(), { can_issue_stock: true });
  await open();
  for (const [label, names, command] of [
    ["Issue Stock", "the foundry issues its starting blanks once", "+relaypair/stock"],
    ["Fund Fleet", "pledges 6 payments of 10000.00cr from the Fleet treasury, the first one now", "+relayfleet/fund"],
    ["Postmaster Consent", "records the Postmaster's consent for good", "+relayfleet/consent yes"],
    ["Remove Pair", "takes the relay pair out of the Long Vigil, and she cannot relay until it is fitted again", "+relayfleet/remove"],
  ] as const) {
    server.commands.length = server.asked.length = 0;
    await press(label);
    expect(server.commands).toEqual([]);
    expect(squad()).toContain(`Press again to send: ${names} ${command}`);
    await fireEvent.click(buttons(`Confirm ${label}`)[0]!);
    // It is on its way, and no other goes out before the answer.
    expect(buttons("Sent — waiting for the game")).toHaveLength(1);
    expect(buttons("Fund Fleet").every((button) => button.disabled)).toBe(true);
    await pass();
    expect(server.commands).toEqual([command]);
    expect(server.asked).toEqual([ASKS]);
  }
  await press("Refit", 1);
  await press("Confirm Refit");
  expect(server.commands.at(-1)).toBe("+relayfleet/refit wo#00000000000000d3");
});

it("asks again in another room, and says that there is no program", async () => {
  network()["relay_fleet"] = null;
  const room = (id: string) =>
    server.deliver("room", { id, name: "Dock", desc: [], exits: [], contents: [], ambient: {} } as unknown as RoomView);
  room("#50");
  await open();
  expect(squad()).toContain("There is no relief program.");
  room("#51");
  await pass();
  expect(server.asked).toContainEqual(ASKS);
  expect(server.commands).toEqual([]);
});
