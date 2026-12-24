// @vitest-environment jsdom
// The parties, the fields, the rigs and the billets (doc 53 unit CL.38a) and the homes (CL.56) of the Squad window on
// their feeds, against the server's own samples.
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { ANSWER_MS, GATHER_MS } from "$lib/stores/portFeeds.svelte";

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

it("asks once when an invitation runs out, also when that read is refused, and as soon when a hint came before", async () => {
  rowsOf(server.frames["party"]!["invitations"])[0]!["expires_utc"] = 1_010;
  await open();
  server.refusal = "Not now.";
  // The hint only marks the answer old. The time runs on from when the answer came.
  await pass(6_000);
  server.change("party/invitations");
  await pass();
  expect(squad()).toContain("Not now.");
  await pass(4_900);
  await pass();
  const both = { feed: "party", params: { sections: ["parties", "invitations"] } };
  expect(server.asked).toEqual([{ feed: "party", params: { sections: ["invitations"] } }, both]);
  for (let i = 0; i < 4; i += 1) await pass(12_000);
  expect(server.asked).toHaveLength(2);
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
  // Nothing waits any more, so the client may ask by itself again.
  server.app.submitUiQuery("+coop/statement");
  expect(server.commands).toEqual(["+field/void", "+coop/statement"]);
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
  expect(server.commands).toEqual(["+field/mark occator_port#1/B=friendly"]);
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

it("marks nobody from an old or a refused list of the fields", async () => {
  holds("port_operations_field.json", "active_fields");
  const list = operations()["active_fields"] as Row;
  list["void_offer"] = null;
  // Five parties are the fewest with a letter that is a bearing too.
  const field = rowsOf(list)[0]!;
  const [own, other] = field["parties"] as [Row, Row];
  field["parties"] = [own, ...["B", "C", "D", "E"].map((letter) => ({ ...other, party: letter }))];
  await open(/^Field/);
  await fireEvent.click(button("E"));
  const friendly = () => screen.getAllByRole<HTMLButtonElement>("button", { name: "Friendly" }).at(-1)!;
  const changed = () => {
    server.change("port.operations/active_fields");
    return tick();
  };
  expect(friendly().disabled).toBe(false);

  // The field settled, and the next answer has not come. Then the server refuses that answer.
  list["rows"] = [];
  await changed();
  await fireEvent.click(friendly());
  expect(friendly().disabled).toBe(true);
  expect(squad()).toContain("Hostile, Friendly, Clear Mark: This list may be out of date, and the letters go with the field.");
  server.refusal = "You're doing that too fast.";
  await pass();
  await fireEvent.click(friendly());
  expect(friendly().disabled).toBe(true);
  server.refusal = null;
  await changed();
  await pass();
  expect(squad()).toContain("No field holds a party of yours.");

  // The next field opens, and the old list still says that there is none.
  await fireEvent.click(button("Mark Hostile"));
  list["rows"] = [field];
  await changed();
  await fireEvent.click(button(/^(Mark|Confirm) Hostile/));
  expect(button(/^(Mark|Confirm) Hostile/).disabled).toBe(true);
  expect(squad()).toContain("It is not known whether you are in a field, and this opens one.");
  server.refusal = "You're doing that too fast.";
  await pass();
  await fireEvent.click(button(/^(Mark|Confirm) Hostile/));
  expect(server.commands).toEqual([]);

  server.refusal = null;
  await changed();
  await pass();
  await fireEvent.click(friendly());
  expect(server.commands).toEqual(["+field/mark occator_port#1/E=friendly"]);
});

it("marks a contact by its bearing on open ground", async () => {
  await open(/^Field/);
  await fireEvent.click(button("E"));
  await fireEvent.click(button("Mark Hostile"));
  await press("Confirm Hostile?");
  expect(server.commands).toEqual(["+field/mark bearing e=hostile"]);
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

/** Rig 1 can go back, and a prospector can be leased. */
const counterIsOpen = () => {
  const rigs = operations()["rigs"] as Row;
  Object.assign((rigs["lease_offers"] as Row[])[0]!, { can_lease: true, lease_blocked_text: null });
  const lease = rowsOf(rigs)[0]!;
  return Object.assign(lease, {
    can_return: true, return_blocked_text: null,
    return_terms: {
      is_write_off: false, restoration_minor: 0, restoration_text: "0.00cr", deposit_released_text: lease["deposit_text"],
      debt_minor: 0, debt_text: "0.00cr",
    },
  });
};
const lost = GATHER_MS + 2 * ANSWER_MS;

it("turns Hand Back and Lease off when the term of a rig ends, until the new terms are there", async () => {
  const lease = counterIsOpen();
  const ends = Number(lease["term_ends_ic"]);
  const term = ends - Number(lease["leased_at_ic"]);
  // Ten seconds of the player's.
  operations()["now_ic"] = ends - 240;
  await open(/^Field/);
  const signs = () => screen.getByTitle<HTMLButtonElement>("Lease Prospector");
  const isOff = () => [button("Hand Back").disabled, signs().disabled];
  expect(isOff()).toEqual([false, false]);
  await pass(9_000);
  await fireEvent.click(button("Hand Back"));
  expect(squad()).toContain("Press again to send: hands rig 1 (OWP-TV-01) back to Occator. 5000.00cr of the deposit comes back.");
  await pass(1_000);
  expect(isOff()).toEqual([true, true]);
  expect(squad()).not.toContain("Press again");
  expect(squad()).toContain("Hand Back: The term of a rig has ended since this list was read.");
  expect(squad()).toContain("Lease: The term of a rig has ended since this list was read.");
  expect(server.asked).toEqual([]);

  // Once, also when the read fails. The old terms do not come back, nor with the tab.
  server.refusal = "Busy.";
  await pass(60_000);
  expect(server.asked).toEqual([asks("rigs")]);
  expect(isOff()).toEqual([true, true]);
  await press(/^Billets/);
  await press(/^Field/);
  expect(isOff()).toEqual([true, true]);

  // One fee of the sample is owed.
  Object.assign(lease, { past_term: true, remaining_term_ic_secs: 0, terms_due: 1, owed_minor: lease["fee_minor"], owed_text: lease["fee_text"] });
  operations()["now_ic"] = ends + 24;
  server.refusal = null;
  server.change("port.operations/rigs");
  await pass();
  expect(isOff()).toEqual([false, false]);
  const settles = "First Occator takes what you owe for rigs past their term: 1400.00cr for rig 1 (OWP-TV-01).";
  await fireEvent.click(signs());
  expect(squad()).toContain(settles);
  await fireEvent.click(button("Hand Back"));
  expect(squad()).toContain(`5000.00cr of the deposit comes back. ${settles}`);
  expect(server.commands).toEqual([]);

  // It is late by one more whole term, and the sum grows.
  await pass((term / 24) * 1_000 - 10_000);
  server.asked.length = 0;
  expect(isOff()).toEqual([false, false]);
  await pass(10_000);
  expect(isOff()).toEqual([true, true]);
  await pass();
  expect(server.asked).toEqual([asks("rigs")]);
});

it("asks for a second press again when what Occator takes first has changed", async () => {
  const lease = counterIsOpen();
  await open(/^Field/);
  await fireEvent.click(button("Hand Back"));
  Object.assign(lease, { past_term: true, terms_due: 1, owed_text: lease["fee_text"] });
  server.change("port.operations/rigs");
  await pass();
  expect(squad()).not.toContain("Press again");
  await press("Hand Back");
  expect(server.commands).toEqual([]);
  await press("Confirm Hand Back");
  expect(server.commands).toEqual(["+tv/1 lease return go"]);
});

it("waits after an act for the read that belongs to it, through a change of the tab", async () => {
  counterIsOpen();
  await open(/^Field/);
  const signs = () => screen.getByTitle<HTMLButtonElement>("Lease Prospector");
  const leases = async () => {
    await fireEvent.click(signs());
    await fireEvent.click(signs());
  };
  // The list shows the trouble of an earlier read.
  server.silent = true;
  server.change("port.operations/rigs");
  await pass(lost);
  expect(squad()).toContain("This may be out of date.");
  await leases();
  await leases();
  expect(server.commands).toEqual(["+tv/lease go"]);
  await press(/^Billets/);
  await press(/^Field/);
  expect(signs().disabled).toBe(true);
  // The read that belongs to it is lost too.
  await pass(lost);
  expect(signs().disabled).toBe(false);
  await leases();
  expect(server.commands).toEqual(["+tv/lease go", "+tv/lease go"]);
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

const home = (at: number) => rowsOf(server.frames["home"]!["homes"])[at]!;
const asksHomes = { feed: "home", params: { sections: ["homes"] } };

it("shows the homes and the places that let the player in, and asks again on a hint", async () => {
  await open(/^Quarters/);
  expect(squad()).toContain("Loft (#0) active Tenants: Pat, RexFunding: exact, contract #0, rent obligation #0");
  expect(squad()).toContain("The Flat (#1) eviction pending Tenants: Pat, QuinnFunding: abstract, unknownInspection: Ironhold (while delinquent)Staff were asked to decide.");
  expect(squad()).toContain("Attic (#3) under review Staff have to repair the records of this home.");
  expect(squad()).toContain("Garden: you are a guest here.");
  // Nothing can be done in the home that is under review.
  expect(screen.getAllByRole("button", { name: "Move Out" })).toHaveLength(2);
  expect(screen.getAllByRole("button", { name: "Admit" })).toHaveLength(2);

  (server.frames["home"]!["guest_of"] as Row)["rows"] = [];
  server.change("home/guest_of");
  await pass();
  expect(server.asked).toEqual([{ feed: "home", params: { sections: ["guest_of"] } }]);
  expect(squad()).toContain("You have no standing invitation.");
  expect(server.commands).toEqual([]);
});

it("moves out on the second press, which says when it ends the home for everybody, and once", async () => {
  await open(/^Quarters/);
  const leave = (at: number) => screen.getAllByRole<HTMLButtonElement>("button", { name: /Move Out$|^Sent/ })[at]!;
  await fireEvent.click(leave(1));
  expect(squad()).toContain("Press again to send: moves you out of The Flat (#1) for good +home/leave #1");
  // Another home is another act.
  await fireEvent.click(leave(0));
  expect(server.commands).toEqual([]);
  expect(squad()).toContain("Press again to send: moves you out of Loft (#0) for good and ends the home for everybody +home/leave #0");
  await fireEvent.click(leave(0));
  await fireEvent.click(leave(0));
  expect([server.commands, leave(0).disabled, leave(1).disabled]).toEqual([["+home/leave #0"], true, true]);
  await pass();
  expect(server.asked).toEqual([asksHomes]);
  expect(leave(0).disabled).toBe(false);
});

it("sends a guest away by number, also one who is gone, and keeps a name until the home has it", async () => {
  home(1)["guests"] = [{ id: "#11", name: null }];
  await open(/^Quarters/);
  expect(squad()).toContain("Guests: 1 of 16 somebody who has left the game Send Away");
  await press("Send Away");
  expect(server.commands).toEqual(["+guest remove #11 home=#1"]);
  expect(server.asked).toEqual([asksHomes]);

  const whom = screen.getByLabelText<HTMLInputElement>("Admit a guest to home 0");
  const admit = () => screen.getAllByRole<HTMLButtonElement>("button", { name: "Admit" })[0]!;
  await fireEvent.input(whom, { target: { value: "gil" } });
  await fireEvent.click(admit());
  expect([server.commands.at(-1), admit().disabled]).toEqual(["+guest add gil home=#0", true]);
  server.deliver("sys", [{ text: "No such player." }]);
  await pass();
  expect([whom.value, admit().disabled]).toEqual(["gil", false]);
  home(0)["guests"] = [{ id: "#9", name: "Gil" }];
  await fireEvent.click(admit());
  await pass();
  expect(whom.value).toBe("");

  Object.assign(home(0), { can_admit_guest: false, admit_guest_blocked_text: "too many: guests per tenancy" });
  await press("Refresh");
  expect(admit().disabled).toBe(true);
  expect(squad()).toContain("Admit: too many: guests per tenancy");
});
