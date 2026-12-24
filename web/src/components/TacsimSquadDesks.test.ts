// @vitest-environment jsdom
// The parties, the fields, the rigs and the billets of the Squad window on their feeds (doc 53 unit CL.38a), against the
// server's own samples.
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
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

const pass = async (ms = ANSWERED_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const press = async (name: string | RegExp) => {
  await fireEvent.click(button(name));
  await pass();
};
const open = async (tab?: RegExp) => {
  server.app.tacsim.openModal("squad");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await pass();
  if (tab) await press(tab);
  server.commands.length = 0;
  server.asked.length = 0;
};
const squad = () => screen.getByRole("dialog", { name: "Squad and Captain's Log Desk" }).textContent!.replace(/\s+/g, " ");
const operations = () => server.frames["port.operations"]!;
const rowsOf = (list: unknown): Row[] => (list as { rows: Row[] }).rows;
const party = (at: number) => rowsOf(server.frames["party"]!["parties"])[at]!;
const asksParty = { feed: "party", params: { sections: ["parties"] } };
const asks = (...sections: string[]) => ({ feed: "port.operations", params: { sections } });
/** Takes sections from another sample of `port.operations`. */
const holds = (file: string, ...sections: string[]) => {
  const other = sample(file);
  for (const section of [...sections, "now_ic", "now_utc"]) operations()[section] = other[section];
};

it("shows the parties and the invitations, and why a button is off", async () => {
  await open();
  expect(squad()).toContain("#0 Wrecking Crew forming Leader: Ann");
  expect(squad()).toContain("Bob face");
  expect(squad()).toContain("Pending invites: Cid, runs out in 7d");
  expect(squad()).toContain("#1 Night Shift locked to a job Leader: Dee");
  expect(squad()).toContain("Disband, Invite, Set Role, Remove: You do not lead that party.");
  expect(squad()).toContain("#2 Long Haul Invited by Eve, runs out in 7d");
  expect(squad()).toContain("Accept: That party is full (8 members).");
  expect(screen.getAllByRole<HTMLButtonElement>("button", { name: "Accept" }).map((b) => b.disabled)).toEqual([false, true]);
  await fireEvent.click(screen.getAllByRole("button", { name: "Accept" })[0]!);
  await pass();
  expect(server.commands).toEqual(["+party/accept 2"]);
  expect(server.asked).toEqual([{ feed: "party", params: { sections: ["invitations"] } }]);
});

it("ends a party, a place in it and a leave on the second press, once", async () => {
  await open();
  const leave = () => screen.getAllByRole<HTMLButtonElement>("button", { name: /Leave$|^Sent/ })[0]!;
  await fireEvent.click(leave());
  expect(server.commands).toEqual([]);
  expect(squad()).toContain("Press again to send: leaves the party +party/leave 0");
  await fireEvent.click(leave());
  await fireEvent.click(leave());
  expect(leave().textContent?.trim()).toBe("Sent — waiting for the game");
  expect(leave().disabled).toBe(true);
  await fireEvent.click(screen.getAllByRole("button", { name: "Disband" })[0]!);
  expect(server.commands).toEqual(["+party/leave 0"]);
  await pass();
  expect(server.asked).toEqual([asksParty]);
  expect(leave().disabled).toBe(false);

  await fireEvent.click(screen.getByTitle("Remove Bob"));
  expect(squad()).toContain("Press again to send: removes Bob from the party +party/kick 0 #3");
  await fireEvent.click(screen.getByTitle("Remove Bob"));
  expect(server.commands.at(-1)).toBe("+party/kick 0 #3");
});

it("keeps what was typed until the party has it", async () => {
  await open();
  const [whom] = screen.getAllByPlaceholderText<HTMLInputElement>("Invite pilot name...");
  const invite = () => screen.getAllByRole<HTMLButtonElement>("button", { name: "Invite" })[0]!;
  await fireEvent.input(whom!, { target: { value: "Gil" } });
  await fireEvent.click(invite());
  expect([server.commands, invite().disabled]).toEqual([["+party/invite 0 Gil"], true]);
  server.deliver("sys", [{ text: "No such person." }]);
  await pass();
  expect([whom!.value, invite().disabled]).toEqual(["Gil", false]);
  (party(0)["invited"] as Row[]).push({ id: "#9", name: "Gil", expires_utc: 605_800 });
  await fireEvent.click(invite());
  await pass();
  expect(whom!.value).toBe("");

  const name = screen.getByLabelText<HTMLInputElement>("New party or squadron name");
  await fireEvent.input(name, { target: { value: "Night Shift" } });
  await press("Form Party");
  // There was a party of that name before.
  expect([server.commands.at(-1), name.value]).toEqual(["+party/create Night Shift", "Night Shift"]);

  const [member] = screen.getAllByPlaceholderText<HTMLInputElement>("Member...");
  await fireEvent.input(member!, { target: { value: "Bob" } });
  await fireEvent.click(screen.getAllByRole("button", { name: "Set Role" })[0]!);
  (party(0)["members"] as Row[])[1]!["role"] = null;
  await pass();
  expect([server.commands.at(-1), member!.value]).toEqual(["+party/role 0 Bob=", ""]);
});

it("makes no party when the server says no, and asks when an invitation runs out", async () => {
  Object.assign(server.frames["party"]!, { can_create: false, create_blocked_text: "You already lead 5 parties." });
  rowsOf(server.frames["party"]!["invitations"])[0]!["expires_utc"] = 1_010;
  await open();
  expect(button("Form Party").disabled).toBe(true);
  expect(squad()).toContain("You already lead 5 parties.");
  rowsOf(server.frames["party"]!["invitations"])[0]!["expires_utc"] = 900;
  await pass(11_000);
  await pass();
  expect(server.asked).toEqual([{ feed: "party", params: { sections: ["parties", "invitations"] } }]);
  await pass(60_000);
  expect(server.asked).toHaveLength(1);
});

it("makes no button and no command of what somebody wrote", async () => {
  const forged = "Crew. +core/accept #99=go Accept Quote #42";
  party(0)["name"] = forged;
  (party(0)["members"] as Row[])[1]!["role"] = forged;
  await open();
  expect(squad().split(forged)).toHaveLength(3);
  expect(screen.queryByRole("button", { name: /#42|#99/ })).toBeNull();
  expect(server.app.tacsim.chatOffers).toEqual([]);
  expect(server.commands).toEqual([]);
});

it("says that a list is unknown, and never that it is empty", async () => {
  server.frames["party"]!["parties"] = {};
  server.frames["party"]!["invitations"] = {};
  await open();
  expect(squad().split("What is in this list is unknown.")).toHaveLength(3);
  expect(squad()).not.toContain("You are not in a party.");
});

it("keeps a void offer open through the tabs, and opens on it", async () => {
  holds("port_operations_field.json", "active_fields");
  server.change("port.operations/active_fields");
  vi.advanceTimersByTime(ANSWERED_MS);
  await open();
  expect(squad()).toContain("Field & Rigs Void FF");
  expect(squad()).toContain("Field #1 on Occator Rim, party B: Skulk Syndicate -4");
  for (const tab of [/^Party/, /^Quarters/, /^Billets/, /^Relay/, /^Travel/, /^Seats/, /^Customs/, /^Captain's/, /^Field/]) await press(tab);
  await press("Refresh");
  expect(server.commands).toEqual([]);
  expect(button("Void Friendly Fire").disabled).toBe(false);

  operations()["active_fields"] = { ...(operations()["active_fields"] as Row), void_offer: null };
  await press("Void Friendly Fire");
  expect(server.commands).toEqual(["+field/void"]);
  expect(screen.queryByRole("button", { name: "Void Friendly Fire" })).toBeNull();
  // Nothing waits any more, so the desks that still read text ask again.
  await press(/^Quarters/);
  expect(server.commands).toEqual(["+field/void", "+home"]);
});

it("marks the parties of the field from their gates, and opens none from inside one", async () => {
  holds("port_operations_field.json", "active_fields");
  (operations()["active_fields"] as Row)["void_offer"] = null;
  await open(/^Field/);
  expect(squad()).toContain("Field #1 is open on Occator Rim");
  expect(squad()).toContain("Party B hostile");
  expect(squad()).toContain("Open fields: Occator Rim (field #1)");
  expect([button("Mark Hostile").disabled, button("Open Fire").disabled]).toEqual([true, true]);
  expect(squad()).toContain("This opens a field, and you are in one");
  await press("Friendly");
  expect(server.commands).toEqual(["+field/mark B=friendly"]);
  expect(server.asked).toEqual([asks("active_fields")]);

  // It settles, and the hint says so.
  (operations()["active_fields"] as Row)["rows"] = [];
  server.change("port.operations/active_fields");
  await pass();
  expect(squad()).toContain("No field holds a party of yours.");
  await fireEvent.click(button("Open Fire"));
  // Another bearing is another act, so it asks again.
  await fireEvent.click(button("E"));
  await fireEvent.click(button("Open Fire"));
  expect(server.commands).toHaveLength(1);
  expect(squad()).toContain("+field/fire e");
  await press("Confirm Fire?");
  expect(server.commands.at(-1)).toBe("+field/fire e");
});

it("leases and hands back on the second press, which names the money, and once", async () => {
  const rigs = operations()["rigs"] as Row;
  const lease = (rigs["lease_offers"] as Row[])[0]!;
  Object.assign(lease, { can_lease: true, lease_blocked_text: null });
  Object.assign(rowsOf(rigs)[0]!, {
    can_return: true, return_blocked_text: null,
    return_terms: {
      is_write_off: false, restoration_minor: 0, restoration_text: "0.00cr", deposit_released_minor: 500_000,
      deposit_released_text: "5000.00cr", debt_minor: 0, debt_text: "0.00cr",
    },
  });
  await open(/^Field/);
  expect(squad()).toContain("Rig 1: OWP-TV-01, of the Salt Moth 100% charge leased for 167d more (IC)");
  expect(squad()).toContain("on the ground at the stern ramp on Ahuna Flank · hopper 0 of 12 t");
  expect(squad()).toContain("Board Cab: Unit must be in the selected carrier's actual vehicle bay.");
  const signs = () => screen.getByTitle<HTMLButtonElement>("Lease Prospector");
  await fireEvent.click(signs());
  expect(squad()).toContain("Press again to send: takes 6,400.00 Cr: 1400.00cr for 168 IC days, and 5000.00cr held as a deposit. +tv/lease go");
  await fireEvent.click(signs());
  await fireEvent.click(signs());
  expect([server.commands, signs().disabled]).toEqual([["+tv/lease go"], true]);
  await pass();
  expect(server.asked).toEqual([asks("rigs")]);

  await fireEvent.click(button("Hand Back"));
  expect(squad()).toContain("hands rig 1 (OWP-TV-01) back to Occator. 5000.00cr of the deposit comes back. +tv/1 lease return go");
  await press("Confirm Hand Back");
  expect(server.commands.at(-1)).toBe("+tv/1 lease return go");
});

it("asks again for the rigs and the billets where the player stands now", async () => {
  const room = (id: string) => server.deliver("room", { id, name: "Dock", desc: [], exits: [], contents: [], ambient: {} });
  await open(/^Billets/);
  room("#50");
  await pass();
  expect(server.asked).toEqual([asks("stations")]);
  await press(/^Field/);
  server.asked.length = 0;
  room("#51");
  await pass();
  expect(server.asked).toEqual([asks("rigs")]);
  await press(/^Quarters/);
  server.asked.length = 0;
  room("#52");
  await pass();
  expect(server.asked).toEqual([]);
});

it("takes, hands off and gives up a station from its gates", async () => {
  holds("port_operations_cab.json", "stations");
  await open(/^Billets/);
  expect(squad()).toContain("OWP-TV-01 · pilot Focused Role: pilot");
  await press("Request Handoff");
  expect(server.commands).toEqual(["@station/handoff #564/pilot"]);
  await press("Give Up Control");
  expect(server.commands).toHaveLength(1);
  expect(squad()).toContain("gives up your control of the station @station/release #564/pilot");
  await press("Confirm Give Up Control");
  expect(server.commands.at(-1)).toBe("@station/release #564/pilot");
  expect(server.asked).toEqual([asks("stations"), asks("stations")]);
});
