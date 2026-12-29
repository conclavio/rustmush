// @vitest-environment jsdom
// The Co-op's desk, the license, the treasury and the lots (doc 53 unit CL.39) against the server's own sample. Numbers and
// amounts are read from the sample, because it is written anew.

import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { icRate } from "$lib/tacsim/icRate.svelte";
import { TREASURY, TREASURY_WORDS } from "$lib/tacsim/treasury";

type Row = Record<string, unknown>;

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => vi.useRealTimers());

const finance = () => server.frames["port.finance"]!;
const rows = (section: string) => (finance()[section] as { rows: Row[] }).rows;
const row = (section: string, which: (row: Row) => boolean = () => true) => rows(section).find(which)!;
const pass = async (ms = ANSWERED_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const text = (of: HTMLElement) => of.textContent!.replace(/\s+/g, " ");
const card = (title: string) => screen.getByRole("group", { name: (name) => name.startsWith(title) });
const button = (of: HTMLElement, name: string) => within(of).getByRole<HTMLButtonElement>("button", { name });
const press = async (of: HTMLElement, name: string) => {
  await fireEvent.click(button(of, name));
  await tick();
};
const asks = () => screen.queryByText(/^Press again to send/)?.textContent?.replace(/\s+/g, " ") ?? "";
const open = async (kind: "coop" | "trade" | "rig" = "coop") => {
  server.app.tacsim.openModal(kind);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await pass();
  server.asked.length = 0;
};
const change = async (...sections: string[]) => {
  server.change(...sections.map((name) => `port.finance/${name}`));
  await pass();
};

describe("the Co-op's desk", () => {
  it("shows the charter, and gives the reasons of the gates that are shut", async () => {
    const coop = finance()["coop"] as Row;
    await open();
    const desk = card(`${coop["hull_name"]} (${coop["mark"]}) — in force`);
    for (const words of [coop["buyout_text"], coop["share_words"], coop["buyout_gap_text"], coop["shares_text"]]) expect(text(desk)).toContain(words);
    const [gap, price] = [coop["buyout_gap_minor"] as number, coop["buyout_minor"] as number];
    expect(screen.getByRole<HTMLProgressElement>("progressbar", { name: "saved for the buyout" }).value).toBeCloseTo((price - gap) / price);
    expect(button(desk, "Buy Her Out").disabled).toBe(true);
    expect(text(desk)).toContain(`Buy Her Out: ${coop["buy_out_blocked_text"]}`);
    expect(text(desk)).toContain(`Hand Her Back: ${coop["release_blocked_text"]}`);
    expect(server.commands).toEqual([]);
  });

  it("buys her out on the second press and once, and asks anew when the price is another one", async () => {
    const coop = finance()["coop"] as Row;
    Object.assign(coop, { can_buy_out: true, buy_out_blocked_text: null });
    await open();
    const desk = () => card(coop["hull_name"] as string);
    await press(desk(), "Buy Her Out");
    expect(asks()).toContain(`pays ${coop["buyout_text"]} and takes the ship's title`);
    coop["buyout_text"] = "7.00cr";
    await change("coop");
    // The figures are not those of the first press.
    await press(desk(), "Buy Her Out");
    expect(server.commands).toEqual([]);
    expect(asks()).toContain("pays 7.00cr");
    await press(desk(), "Confirm Buy Her Out");
    expect(server.commands).toEqual(["+coop/buyout"]);
    const sent = within(desk()).getByRole<HTMLButtonElement>("button", { name: /^Sent/ });
    expect(sent.disabled).toBe(true);
    await fireEvent.click(sent);
    await pass();
    expect(server.commands).toHaveLength(1);
    expect(button(desk(), "Buy Her Out").disabled).toBe(false);
  });

  it("names what is given up with the ship, and has no button for what nobody can read", async () => {
    const coop = finance()["coop"] as Row;
    Object.assign(coop, { can_release: true, release_blocked_text: null });
    const { reaction_mass_t: mass, crew_days: days } = coop["release_forfeits"] as Row;
    await open();
    await press(card(coop["hull_name"] as string), "Hand Her Back");
    expect(asks()).toContain(`with ${mass} t of reaction mass and ${days} crew-days of stores`);
    coop["release_forfeits"] = { reaction_mass_t: mass, crew_days: null };
    await change("coop");
    expect(button(card(coop["hull_name"] as string), "Hand Her Back").disabled).toBe(true);
    expect(text(card(coop["hull_name"] as string))).toContain("The server did not say all of its terms.");
  });

  it("does not call a charter in force whose lease does not stand, and says so when there is none", async () => {
    const coop = finance()["coop"] as Row;
    coop["in_force"] = false;
    await open();
    expect(card(coop["hull_name"] as string).getAttribute("aria-label")).toMatch(/ — not in force$/);
    delete coop["in_force"];
    await change("coop");
    expect(card(coop["hull_name"] as string).getAttribute("aria-label")).toMatch(/ — unknown$/);
    finance()["coop"] = { record_unreadable: true };
    await change("coop");
    expect(text(screen.getByRole("region", { name: "your charter" }))).toContain("Your charter cannot be read.");
    finance()["coop"] = null;
    await change("coop");
    expect(text(screen.getByRole("region", { name: "your charter" }))).toContain("You hold no charter.");
  });

  it("signs on with the server's terms on the second press, and not where nobody signs", async () => {
    const offer = finance()["coop_offer"] as Row;
    await open();
    const desk = () => card("What the Co-op offers");
    expect(text(desk())).toContain(`Free ships: ${offer["free_ship_count"]} of ${offer["ship_count"]}.`);
    expect(text(desk())).toContain(`Sign On: ${offer["enroll_blocked_text"]}`);
    Object.assign(offer, { can_enroll: true, enroll_blocked_text: null });
    await change("coop_offer");
    await fireEvent.input(screen.getByLabelText("charter hull name"), { target: { value: "" } });
    expect(text(desk())).toContain("Give the ship a name first.");
    await fireEvent.input(screen.getByLabelText("charter hull name"), { target: { value: "Lark" } });
    await press(desk(), "Sign On");
    expect(asks()).toContain(`signs on with the Lark: the Co-op takes ${offer["share_words"]} of the trading margin, the buyout is ${offer["buyout_text"]}`);
    await press(desk(), "Confirm Sign On");
    expect(server.commands).toEqual(["+coop/enroll Lark"]);
  });

  it("asks for the license again when the player's money changes, for no hint of it tells of that", async () => {
    const license = server.frames["port.operations"]!["license"] as Row;
    const trade = server.frames["port.trade"]!;
    Object.assign(license, { can_buy: false, buy_blocked_text: "You hold no credit account to pay from." });
    trade["balance_minor"] = 0;
    await open();
    expect(button(card("Prospecting license"), "Extend License").disabled).toBe(true);
    // They sign on with the Co-op.
    Object.assign(license, { can_buy: true, buy_blocked_text: null });
    trade["balance_minor"] = 2_500_000;
    server.change("port.trade/ship");
    await pass();
    await pass();
    expect(button(card("Prospecting license"), "Extend License").disabled).toBe(false);
  });

  it("buys a term of the license with the server's price", async () => {
    const license = server.frames["port.operations"]!["license"] as Row;
    await open();
    const desk = card("Prospecting license: in force");
    await press(desk, "Extend License");
    expect(asks()).toContain(`pays ${license["fee_text"]} for ${license["term_ic_days"]} IC days of the prospecting license`);
    await press(desk, "Confirm Extend License");
    expect(server.commands).toEqual(["+license/buy go"]);
    // A price that is not there is no price.
    delete license["fee_text"];
    server.change("port.operations/license");
    await pass();
    expect(button(card("Prospecting license"), "Extend License").disabled).toBe(true);
  });
});

describe("the treasury", () => {
  it("shows an approver the amount and the payee, and signs on the second press", async () => {
    const request = row("approvals");
    const [account] = request["accounts"] as Row[];
    const [payee] = request["payees"] as Row[];
    await open();
    const desk = card(`Request #${request["id"]} from`);
    expect(text(desk)).toContain(`Account #${account!["id"]} is to pay ${account!["amount_text"]}: ${account!["approved_count"]} of ${account!["needed_count"]} signatures.`);
    expect(text(desk)).toContain(`Who is paid: ${payee!["name"]} (account #${payee!["id"]})`);
    await press(desk, "Approve");
    expect(asks()).toContain(`signs for ${account!["amount_text"]} from account #${account!["id"]} to ${payee!["name"]}`);
    await press(desk, "Confirm Approve");
    expect(server.commands).toEqual([`@econ/approve #${request["id"]}`]);
  });

  it("signs for nothing whose amount or payee was not kept, and lets the player deny it", async () => {
    const request = row("approvals");
    (request["accounts"] as Row[])[0]!["amount_text"] = null;
    request["payees"] = [];
    await open();
    const desk = card(`Request #${request["id"]}`);
    expect(button(desk, "Approve").disabled).toBe(true);
    expect(text(desk)).toContain("an amount that was not kept");
    expect(button(desk, "Deny").disabled).toBe(false);
  });

  it("does not name an account or an owner that the player may not look at", async () => {
    const request = row("approvals");
    request["payees"] = [{ kind: "account", id: null, name: null }];
    request["organization_name"] = null;
    await open();
    expect(text(card(`Request #${request["id"]}`))).toContain("Who is paid: an account that you may not look at");
    expect(text(card(`Request #${request["id"]}`))).toContain("for an organization that is hidden from you");
  });

  it("releases a hold with its amount, and has no button for an escrow", async () => {
    const hold = row("holds", (held) => held["can_release"] === true);
    rows("holds").push({ ...hold, id: 901, purpose: "contract", contract_id: 14, reason: null, beneficiary: null, can_release: false, release_blocked_text: "no" });
    await open();
    const escrow = card("Hold #901");
    expect(text(escrow)).toContain("It is the escrow of contract #14, which alone pays it out or gives it back.");
    expect(within(escrow).queryAllByRole("button")).toEqual([]);
    await press(card(`Hold #${hold["id"]}`), "Release");
    expect(asks()).toContain(`gives ${hold["amount_text"]} back to account #${hold["account_id"]}`);
    await press(card(`Hold #${hold["id"]}`), "Confirm Release");
    expect(server.commands).toEqual([`@hold/release #${hold["id"]}`]);
  });

  it("takes a hold that is for the player into an account of their own, whole", async () => {
    const own = row("accounts", (account) => account["is_personal"] === true);
    Object.assign(row("holds"), { id: 902, role: "payee", account_id: null, can_release: true, can_capture: true, capture_blocked_text: null });
    const held = row("holds", (hold) => hold["id"] === 902);
    await open();
    await press(card("Hold #902"), `Take It into #${own["id"]}`);
    expect(asks()).toContain(`takes ${held["amount_text"]} into account #${own["id"]}`);
    await press(card("Hold #902"), `Confirm Take It into #${own["id"]}`);
    expect(server.commands).toEqual([`@hold/capture #902=#${own["id"]} ${held["amount_minor"]}`]);
  });

  it("offers the acts on a debt to the one who is owed, and none to the one who owes", async () => {
    const debt = row("obligations");
    rows("obligations").push({ ...debt, id: 903, role: "creditor", status: "delinquent", can_reinstate: true, reinstate_blocked_text: null, can_cancel: true, cancel_blocked_text: null });
    await open();
    expect(within(card(`Debt #${debt["id"]}`)).queryAllByRole("button")).toEqual([]);
    expect(button(card("Debt #903"), "Advance").disabled).toBe(true);
    await press(card("Debt #903"), "Forgive");
    expect(asks()).toContain(`forgives the debt of ${debt["amount_text"]}`);
    await press(card("Debt #903"), "Reinstate");
    await press(card("Debt #903"), "Confirm Reinstate");
    expect(server.commands).toEqual(["@obligation/reinstate #903"]);
  });

  it("accepts a contract with what it costs and pays, and attests its first condition", async () => {
    const offered = row("contracts", (contract) => contract["can_accept"] === true);
    const [first] = offered["conditions"] as Row[];
    await open();
    const desk = () => card(`Contract #${offered["id"]}`);
    expect(text(desk())).toContain(`you get ${(offered["outcomes"] as Row[])[0]!["you_get_text"]}`);
    await press(desk(), "Accept");
    expect(asks()).toContain(`accepts contract #${offered["id"]} for yourself and puts in ${offered["you_pay_text"]}`);
    // The first condition has the number 0.
    expect(first!["number"]).toBe(0);
    expect(button(desk(), "Attest 0").disabled).toBe(true);
    Object.assign(first!, { can_attest: true, attest_blocked_text: null });
    await change("contracts");
    await press(desk(), "Attest 0");
    await press(desk(), "Confirm Attest 0");
    expect(server.commands).toEqual([`@contract/attest #${offered["id"]}=0`]);
    // The terms of a draft may not add up.
    offered["you_pay_text"] = null;
    await change("contracts");
    expect(button(desk(), "Accept").disabled).toBe(true);
  });

  it("accepts a contract for the party that the press names, and asks anew when it is another one", async () => {
    const offered = row("contracts", (contract) => contract["can_accept"] === true);
    await open();
    const desk = () => card(`Contract #${offered["id"]}`);
    await press(desk(), "Accept");
    // Their own side is done, and the row is of the organization that they speak for too.
    const own = { is_personal: offered["is_personal"], accept_as: offered["accept_as"] };
    Object.assign(offered, { is_personal: false, organization_id: 5, organization_name: "Blue Line", accept_as: "org:5" });
    await change("contracts");
    await press(desk(), "Accept");
    expect(server.commands).toEqual([]);
    expect(asks()).toContain(`accepts contract #${offered["id"]} for Blue Line and puts in ${offered["you_pay_text"]}`);
    await press(desk(), "Confirm Accept");
    expect(server.commands).toEqual([`@contract/accept #${offered["id"]} as=org:5`]);
    for (const unsaid of [{ accept_as: null }, { accept_as: undefined }, { accept_as: "org:5", organization_name: null }]) {
      Object.assign(offered, unsaid);
      await change("contracts");
      expect(button(desk(), "Accept").disabled).toBe(true);
    }
    Object.assign(offered, own);
    await change("contracts");
    await press(desk(), "Accept");
    await press(desk(), "Confirm Accept");
    expect(server.commands.at(-1)).toBe(`@contract/accept #${offered["id"]} as=${own.accept_as}`);
  });

  it("offers of a contract only what its state allows, and both ways to agree on a disputed one", async () => {
    const live = row("contracts", (contract) => contract["state"] === "active");
    await open();
    const names = () => within(card(`Contract #${live["id"]}`)).getAllByRole("button").map((node) => node.textContent!.trim());
    expect(names()).toContain("Dispute");
    expect(names()).not.toContain("Accept");
    Object.assign(live, { state: "disputed", can_dispute: false, can_agree: true, agree_blocked_text: null });
    await change("contracts");
    expect(names()).toEqual(expect.arrayContaining(["Agree to Settle", "Agree to Refund"]));
    expect(names()).not.toContain("Dispute");
  });

  it("pays on the second press that names the accounts, and not from one that the player may not use", async () => {
    const own = row("accounts", (account) => account["may_spend"] === true);
    const other = row("accounts", (account) => account["may_spend"] === false);
    await open();
    await press(card(`#${own["id"]} `), "Pay From");
    await fireEvent.input(screen.getByLabelText("account to pay into"), { target: { value: "77" } });
    const form = card("Pay, or set money aside");
    await press(form, "Pay");
    expect(asks()).toContain(`from account #${own["id"]} into account #77`);
    await press(form, "Confirm Pay");
    expect(server.commands).toEqual([`@econ/pay #${own["id"]}=#77 10000`]);
    await pass();
    await press(card(`#${other["id"]} `), "Pay From");
    expect(button(form, "Pay").disabled).toBe(true);
    expect(text(form)).toContain(`You may not pay from account #${other["id"]}.`);
  });

  it("says that a list was cut or is empty, and that a lost answer is neither", async () => {
    const list = finance()["approvals"] as Row;
    Object.assign(list, { total: 5, truncated: true });
    await open();
    const desk = () => text(screen.getByRole("region", { name: "treasury" }));
    expect(desk()).toContain("4 more not shown.");
    for (const name of TREASURY) finance()[name] = { rows: [], total: 0, truncated: false };
    await change(...TREASURY);
    for (const name of TREASURY) expect(desk()).toContain(TREASURY_WORDS[name][1]);
    finance()["holds"] = {};
    await change("holds");
    expect(desk()).toContain("What is in this list is unknown.");
  });

  it("asks when a request has lapsed, also when another list was read again meanwhile", async () => {
    for (const name of TREASURY) if (name !== "approvals") finance()[name] = { rows: [], total: 0, truncated: false };
    row("approvals")["expires_utc"] = (finance()["now_utc"] as number) + 100;
    await open();
    await pass(90_000);
    await change("accounts");
    server.asked.length = 0;
    await pass(71_000);
    expect(server.asked.filter((ask) => ask.feed === "port.finance")).toHaveLength(1);
  });

  it("asks again once when a time on the screen has passed that no hint tells of", async () => {
    const request = row("approvals");
    for (const name of TREASURY) if (name !== "approvals") finance()[name] = { rows: [], total: 0, truncated: false };
    request["expires_utc"] = (finance()["now_utc"] as number) + 100;
    await open();
    await pass(100_000);
    expect(server.asked).toEqual([]);
    // One answer starts one timer, also when the read fails.
    server.refusal = "Busy.";
    await pass(61_000);
    await pass(600_000);
    expect(server.asked.filter((ask) => ask.feed === "port.finance")).toHaveLength(1);
  });

  it("waits for the read after an act, whatever failed before it and also after another tab", async () => {
    const debt = { ...row("obligations"), role: "creditor", can_cancel: true, cancel_blocked_text: null };
    finance()["obligations"] = { rows: [debt], total: 1, truncated: false };
    await open();
    server.refusal = "Busy.";
    await change("obligations");
    const theirs = () => card(`Debt #${debt["id" as keyof typeof debt]}`);
    await press(theirs(), "Forgive");
    await press(theirs(), "Confirm Forgive");
    expect(server.commands).toHaveLength(1);
    // The player leaves before the list is asked for, and comes back.
    server.app.tacsim.openModal("trade");
    await pass();
    server.app.tacsim.openModal("coop");
    await tick();
    expect(within(theirs()).getByRole<HTMLButtonElement>("button", { name: /^Sent/ }).disabled).toBe(true);
    // The read that belongs to it fails too. Nobody waits any more.
    await pass();
    expect(button(theirs(), "Forgive").disabled).toBe(false);
  });
});

describe("the license beside another desk", () => {
  // The second one is longer than a day.
  it.each([100, 100_000])("is asked for once when its term ended after %i seconds", async (secs) => {
    const operations = server.frames["port.operations"]!;
    Object.assign(operations["license"] as Row, {
      status: "in_force",
      expires_ic: (operations["now_ic"] as number) + secs * icRate(),
      lapses_ic: (operations["now_ic"] as number) + 10 * secs * icRate(),
    });
    await open("rig");
    expect(screen.queryByRole("region", { name: "prospecting license" })).toBeNull();
    const asked = () => server.asked.filter((ask) => ask.feed === "port.operations");
    await pass(secs * 1_000);
    expect(asked()).toEqual([]);
    await pass(62_000);
    expect(asked()).toHaveLength(1);
  });
});

describe("the lots in the vaults", () => {
  const lots = async () => {
    await open("trade");
    await press(document.body, "Inspect Lots");
    await pass();
  };

  it("splits and merges on one press, and dissolves on the second", async () => {
    const [one, two] = rows("lots");
    await lots();
    const what = `${one!["quantity"]} × ${one!["good_label"]}`;
    const first = () => screen.getAllByRole("group", { name: (name) => name.startsWith(what) })[0]!;
    expect(server.commands).toEqual([]);
    await press(first(), "Merge with 1 Alike");
    expect(server.commands).toEqual([`@inv/merge ${one!["lot"]},${two!["lot"]}`]);
    await pass();
    await fireEvent.input(screen.getByLabelText(`split quantity for ${one!["lot"]}`), { target: { value: "99" } });
    await press(first(), "Split");
    expect(server.commands.at(-1)).toBe(`@inv/split ${one!["lot"]}=${(one!["quantity"] as number) - 1}`);
    await pass();
    await press(first(), "Dissolve");
    expect(server.commands).toHaveLength(2);
    await press(first(), "Confirm Dissolve");
    expect(server.commands.at(-1)).toBe(`@inv/dissolve ${one!["lot"]}`);
  });

  it("makes one lot on a double press, and the next one when the list has been read again", async () => {
    await lots();
    await press(document.body, "Crystallize Lot");
    const sent = within(screen.getByLabelText("crystallize pooled cargo into lot")).getByRole<HTMLButtonElement>("button", { name: /^Sent/ });
    expect(sent.disabled).toBe(true);
    await fireEvent.click(sent);
    expect(server.commands).toHaveLength(1);
    expect(server.commands[0]).toMatch(/^@inv\/crystallize /);
    await pass();
    await press(document.body, "Crystallize Lot");
    expect(server.commands).toHaveLength(2);
  });

  it("gives the reason beside a lot that a listing holds", async () => {
    const held = row("lots", (lot) => lot["is_listed"] === true);
    // The same names, so that only one card has them.
    finance()["lots"] = { rows: [held], total: 1, truncated: false };
    await lots();
    const desk = card(`${held["quantity"]} × ${held["good_label"]}`);
    expect(text(desk)).toContain("A listing that sells it holds it.");
    expect(text(desk)).toContain(`Dissolve: ${held["dissolve_blocked_text"]}`);
    delete held["is_listed"];
    await change("lots");
    expect(text(card(`${held["quantity"]} × ${held["good_label"]}`))).toContain("Whether a listing holds it is unknown.");
  });
});
