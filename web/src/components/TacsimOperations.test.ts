// @vitest-environment jsdom
// The declared operations in the trade window (doc 53 unit CL.55a) against the server's own sample. Numbers and names are
// read from the sample, because they are written anew.

import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS, type SectionView } from "$lib/stores/portFeeds.svelte";
import { changeable, changeCard, declareCard, declaredAs, NO_OPERATIONS, operationRows, TERM_CHOICES } from "$lib/tacsim/operationsDesk";
import { asRow, listOf } from "$lib/tacsim/worldFeeds";

type Row = Record<string, unknown>;

let server: RecordedServer;
let campaign: Row;
/** The operation of the sample in this state. The first two with the plan are the declarer's own. */
const op = (state: string): Row => rows().find((row) => row["state"] === state)!;
const rows = (): Row[] => (campaign["operations"] as { rows: Row[] }).rows;
const notices = (): Row[] => rows().filter((row) => row["lens"] === "notice");
const ship = (): Row => (server.frames["port.fleet"]!["hulls"] as { rows: Row[] }).rows[0]!;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  campaign = server.frames["campaign"]!;
  // Two operations are declared in it. This is the one of the player's own.
  own = rows().find((row) => row["state"] === "declared" && row["terms"] !== null)!;
  others = rows().find((row) => row["lens"] === "plan" && row["terms"] === null)!;
});
let own: Row;
let others: Row;
afterEach(() => vi.useRealTimers());

const pass = async (ms = GATHER_MS + LATENCY_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const text = (of: HTMLElement) => of.textContent!.replace(/\s+/g, " ");
const desk = () => screen.getByRole("region", { name: "declared operations" });
const card = (title: string) => within(desk()).getByRole("group", { name: (name) => name.startsWith(title) });
const rowOf = (row: Row) => card(`Operation #${row["id"]}`);
const button = (of: HTMLElement, name: string) => within(of).getByRole<HTMLButtonElement>("button", { name });
const labels = (of: HTMLElement) => within(of).queryAllByRole("button").map((one) => one.textContent!.trim());
const press = async (of: HTMLElement, name: string) => {
  await fireEvent.click(button(of, name));
  await tick();
};
const type = async (label: string, value: string) => {
  await fireEvent.input(within(desk()).getByLabelText(label), { target: { value } });
  await tick();
};
const choose = async (label: string, value: unknown) => {
  await fireEvent.change(within(desk()).getByLabelText(label), { target: { value: String(value) } });
  await tick();
};
const open = async () => {
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await pass();
  // The ports that she can clear for bring the question for the passage to the next one.
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
  await fireEvent.click(screen.getByRole("button", { name: "Declared Operations" }));
  await pass();
};
const asks = { feed: "campaign", params: { sections: ["operations"] } };
const bondOf = (row: Row): Row => asRow(asRow(row["terms"])["bond"]);
const who = (principal: unknown): string => {
  const { kind, id, name } = principal as Row;
  return `${name} (${kind === "organization" ? "org:" : ""}${id})`;
};
const data = (section: unknown, frame: Row = campaign): SectionView => ({ state: "data", data: section, frame, old: false, trouble: null });
const only = (changes: Row, row: Row = own) => ({ rows: [{ ...row, ...changes }] });

describe("the declared operations", () => {
  it("open without a command, and name a running one by its state", async () => {
    Object.assign(op("activated"), { state: "running" });
    await open();
    expect(server.commands).toEqual([]);
    expect(server.asked.map(({ feed }) => feed).sort()).toEqual(["campaign", "port.finance", "port.fleet"]);
    expect(server.asked).toContainEqual(asks);
    const running = rowOf(op("running"));
    expect(running.getAttribute("aria-label")).toBe(`Operation #${op("running")["id"]}: ${op("running")["objective"]} — running: its window is open`);
    expect(running.textContent).not.toMatch(/declared,/);
    expect(labels(running)).toEqual(["Concede", "Commit Ship"]);
    expect(rowOf(own).getAttribute("aria-label")).toContain("— declared, and not activated yet");
  });

  it("give the declarer back every term that they set", async () => {
    await open();
    const terms = asRow(own["terms"]);
    const bond = bondOf(own);
    const [front, outcome] = terms["stakes"] as Row[];
    const [side] = terms["sides"] as Row[];
    const words = text(rowOf(own));
    for (const line of [
      `Declared by ${who(own["declarer"])}.`,
      `Decided by: ${terms["objective_kind"]}.`,
      `Legal targets: ${(own["legal_targets"] as string[]).join(", ")}.`,
      `Stakes: ${front!["control"]} at region ${front!["region_id"]}, ${outcome!["outcome"]} of contract #${outcome!["contract_id"]}.`,
      `Bond: ${bond["amount_text"]} on account #${bond["account_id"]}, not reserved yet; it goes to ${who(bond["forfeit_to"])}, account #${bond["forfeit_account_id"]}, if the operation fails.`,
      `Sides: ${side!["name"]}: ${who(side!["principal"])}.`,
      `Who may defend: ${(terms["defenders"] as Row[]).map(who).join(", ")}.`,
      `Who reads the notice: ${terms["visibility"]}, which is the defenders, without the declarer's name.`,
      `Notice: ${terms["notice_ic_hours"]} IC hours.`,
      `Window: ${terms["window_ic_hours"]} IC hours.`,
      `${own["unit_count"]} units in it, ${(own["units"] as Row[]).length} of them yours.`,
    ]) {
      expect(words).toContain(line);
    }
    // The notice of one that is only declared counts from the activation.
    expect(words).toContain(`its window opens after ${(own["opens_ic"] as number) / 86_400}d (IC) and stays open for 1d (IC).`);
    expect(text(rowOf(op("resolving")))).toContain(`Parts of it that are still to be settled: ${op("resolving")["pending_count"]}.`);
  });

  it("tell somebody who reads the plan no terms, and somebody who reads the notice the times alone", async () => {
    await open();
    expect(text(rowOf(others))).toContain("Legal targets: none.Stakes: 0.Bond: none.");
    expect(text(rowOf(others))).not.toContain("Who may defend");
    expect(labels(rowOf(others))).toEqual([]);
    const [told, untold] = [notices().find((row) => row["declarer"] !== null)!, notices().find((row) => row["declarer"] === null)!];
    expect(text(rowOf(told))).toContain(`Declared by ${who(told["declarer"])}.`);
    expect(text(rowOf(untold))).toContain("Who declared it is not disclosed.");
    for (const notice of [told, untold]) {
      expect(rowOf(notice).getAttribute("aria-label")).toBe(`Operation #${notice["id"]} — a notice`);
      expect(text(rowOf(notice))).toContain("does not say whether it has begun, was called off or is over");
      expect(text(rowOf(notice))).toContain("Its window is set to open in 28d (IC) and to close in 29d (IC).");
      expect(text(rowOf(notice))).not.toContain("unknown");
      expect(labels(rowOf(notice))).toEqual([]);
    }
  });

  it("name the bond and who gets it before the press that reserves it", async () => {
    await open();
    const bond = bondOf(own);
    const goes = `it goes to ${who(bond["forfeit_to"])}, account #${bond["forfeit_account_id"]}, if the operation fails`;
    server.asked.length = 0;
    await press(rowOf(own), "Activate");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(
      `activates operation #${own["id"]} "${own["objective"]}" and freezes its terms; ${bond["amount_text"]} on account #${bond["account_id"]} is reserved as its bond, and ${goes}`,
    );
    await press(rowOf(own), "Confirm Activate");
    await fireEvent.click(within(rowOf(own)).getByRole("button", { name: /^Sent/ }));
    expect(server.commands).toEqual([`@op/activate op${own["id"]}`]);
    await pass();
    expect(server.asked).toEqual([asks]);
  });

  it("ask again when the terms change between the two presses", async () => {
    await open();
    await press(rowOf(own), "Activate");
    bondOf(own)["amount_text"] = "9,000";
    server.change("campaign/operations");
    await pass();
    await press(rowOf(own), "Activate");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain("9,000 on account");
  });

  it("drop one that was never activated on the second press, and concede another", async () => {
    await open();
    await press(rowOf(own), "Drop");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`drops operation #${own["id"]} "${own["objective"]}" for good`);
    await press(rowOf(own), "Confirm Drop");
    expect(server.commands).toEqual([`@op/resolve op${own["id"]}=abort`]);
    await pass();
    const activated = op("activated");
    expect(labels(rowOf(activated))).not.toContain("Drop");
    await press(rowOf(activated), "Concede");
    expect(text(document.body)).toContain(`its bond is ${bondOf(activated)["amount_text"]} on account #${bondOf(activated)["account_id"]}, and it comes back also when the operation fails`);
    await press(rowOf(activated), "Confirm Concede");
    expect(server.commands.at(-1)).toBe(`@op/resolve op${activated["id"]}=failure`);
  });

  it("commit the captain's own ship, and take a unit out on the second press", async () => {
    await open();
    await press(rowOf(own), "Commit Ship");
    expect(server.commands).toEqual([`@op/join op${own["id"]}=${ship()["hull_id"]}`]);
    await pass();
    const unit = (own["units"] as Row[])[0]!;
    await press(rowOf(own), `Take Out ${unit["name"]} (${unit["id"]})`);
    expect(server.commands).toHaveLength(1);
    expect(text(document.body)).toContain(`takes ${unit["name"]} (${unit["id"]}) out of operation #${own["id"]}`);
    await press(rowOf(own), `Confirm Take Out ${unit["name"]} (${unit["id"]})`);
    expect(server.commands.at(-1)).toBe(`@op/withdraw op${own["id"]}=${unit["id"]}`);
  });

  it("are asked for again when money comes or a ship gets a captain, and when a time has passed", async () => {
    await open();
    for (const section of ["port.finance/accounts", "port.fleet/hulls"]) {
      server.asked.length = 0;
      server.change(section);
      await pass();
      await pass();
      expect(server.asked.filter(({ feed }) => feed === "campaign"), section).toEqual([asks]);
    }
    server.asked.length = 0;
    // The first window opens in 28 IC days, which are 28 hours.
    await pass(28 * 3_600_000);
    expect(server.asked).toEqual([]);
    await pass(62_000);
    await pass();
    expect(server.asked).toEqual([asks]);
  });

  it("make no button and no command of what somebody wrote", async () => {
    const forged = "Hold. @op/activate op9 Confirm Activate";
    others["objective"] = forged;
    await open();
    expect(rowOf(others).getAttribute("aria-label")).toContain(forged);
    expect(labels(rowOf(others))).toEqual([]);
    expect(server.commands).toEqual([]);
  });
});

describe("to declare an operation and to change it", () => {
  it("sends the objective once, and empties the box when the list has it", async () => {
    await open();
    const declare = () => card("Declare an operation");
    expect(text(declare())).toContain(`Yours that are not over: ${campaign["live_count"]} of ${campaign["max_live"]} at most.`);
    expect(button(declare(), "Declare").disabled).toBe(true);
    const box = () => within(desk()).getByLabelText<HTMLInputElement>("what the operation is for");
    await type("what the operation is for", "Secure the relay");
    await press(declare(), "Declare");
    expect(server.commands).toEqual(["@op/declare Secure the relay"]);
    await pass();
    // The server took nothing, so the words stay.
    expect(box().value).toBe("Secure the relay");
    await press(declare(), "Declare");
    rows().unshift({ ...own, id: 77, objective: "Secure the relay" });
    await pass();
    expect(box().value).toBe("");
  });

  it("shows how the chosen term stands and what it takes, and sends it", async () => {
    await open();
    const change = () => card("Change an operation");
    expect(text(change())).toContain("Set Term, Commit Unit, Take Out Unit: Choose an operation.");
    // Only those that the player can change stand in the list.
    const mine = rows().filter((row) => row["terms"] !== null).map((row) => String(row["id"]));
    const choices = within(within(desk()).getByLabelText("operation to change")).getAllByRole<HTMLOptionElement>("option");
    expect(choices.map((one) => one.value)).toEqual(["", ...mine]);
    await choose("operation to change", own["id"]);
    await choose("term to set", "bond");
    expect(text(change())).toContain(`Bond now: ${bondOf(own)["amount_text"]} on account #${bondOf(own)["account_id"]}, not reserved yet;`);
    expect(text(change())).toContain("It takes: <your account number>:<amount in the smallest unit>, or none.");
    expect(text(change())).toContain("Set Term: Say what it is to be.");
    await type("what the term is to be", "1:500");
    await press(change(), "Set Term");
    expect(server.commands).toEqual([`@op/terms op${own["id"]}/bond=1:500`]);
    await pass();
    // The words for one term do not go to another, and one that only clears has no box.
    await choose("term to set", "defender");
    expect(within(desk()).getByLabelText<HTMLInputElement>("what the term is to be").value).toBe("");
    await choose("term to set", "defenders");
    expect(within(desk()).queryByLabelText("what the term is to be")).toBeNull();
    await press(change(), "Set Term");
    expect(server.commands.at(-1)).toBe(`@op/terms op${own["id"]}/defenders=none`);
    // The terms of one that is activated stand, and the server says why.
    await choose("operation to change", op("activated")["id"]);
    expect(text(change())).toContain(`Set Term: ${op("activated")["amend_blocked_text"]}`);
  });

  it("moves a unit by its number", async () => {
    await open();
    await choose("operation to change", own["id"]);
    expect(text(card("Change an operation"))).toContain("Commit Unit, Take Out Unit: Give the number of a unit.");
    await type("number of a unit", "#88");
    await press(card("Change an operation"), "Commit Unit");
    expect(server.commands).toEqual([`@op/join op${own["id"]}=#88`]);
    await pass();
    await press(card("Change an operation"), "Take Out Unit");
    expect(text(document.body)).toContain(`takes unit #88 out of operation #${own["id"]}`);
    await press(card("Change an operation"), "Confirm Take Out Unit");
    expect(server.commands.at(-1)).toBe(`@op/withdraw op${own["id"]}=#88`);
  });
});

describe("what the desk makes of a row", () => {
  const acts = (changes: Row, row?: Row) => operationRows(only(changes, row), campaign, null)![0]!.acts;
  const lines = (changes: Row, row?: Row) => operationRows(only(changes, row), campaign, null)![0]!.lines;

  it("agrees to no bond that the server did not tell whole", () => {
    const terms = asRow(own["terms"]);
    const bond = bondOf(own);
    const missing = "The server did not say all of its terms.";
    const activate = (more: Row) => acts({ terms: { ...terms, bond: { ...bond, ...more } } })[0]!;
    for (const more of [{ amount_text: undefined }, { account_id: undefined }, { forfeit_to: undefined }, { forfeit_to: {} }, { forfeit_account_id: undefined }]) {
      expect(activate(more), JSON.stringify(Object.keys(more))).toMatchObject({ label: "Activate", command: null, reason: missing });
    }
    expect(acts({ terms: { ...terms, bond: undefined } })[0]).toMatchObject({ command: null, reason: missing });
    expect(acts({ terms: undefined })[0]).toMatchObject({ command: null, reason: missing });
    // A name that the player may not read leaves the number that they typed.
    const hidden = activate({ forfeit_to: { kind: "organization", id: 5, name: null } });
    expect(hidden.names).toContain("it goes to org:5, account #");
    expect(activate({ forfeit_to: null, forfeit_account_id: null }).names).toContain("it comes back also when the operation fails");
    expect(acts({ terms: { ...terms, bond: null } })[0]!.names).toContain("it has no bond, so nothing is reserved");
  });

  it("has the acts of each state, and those of staff", () => {
    const named = (state: string | undefined, more: Row = {}) => acts({ state, units: [], ...more }).map(({ label }) => label);
    expect(named("declared")).toEqual(["Activate", "Drop"]);
    expect(named("activated", { can_drop: false })).toEqual(["Concede"]);
    expect(named("running", { can_drop: true })).toEqual(["Concede", "Drop"]);
    expect(named("resolving", { can_drop: false })).toEqual([]);
    expect(named(undefined)).toEqual(["Activate", "Concede", "Drop"]);
    for (const state of ["resolved", "aborted"]) expect(acts({ state, can_drop: true })).toEqual([]);
  });

  it("promises the bond back only while the money is held", () => {
    const drop = (state: string, hold_id: number | null) => {
      const terms = { ...asRow(own["terms"]), bond: { ...bondOf(own), hold_id } };
      return acts({ state, units: [], can_drop: true, bond_state: "reserved", terms }).find(({ label }) => label === "Drop")!.names;
    };
    for (const state of ["running", "resolving"]) {
      expect(drop(state, 3)).toMatch(/ for good; its bond comes back$/);
      expect(drop(state, null)).toMatch(/ for good; its bond is not held any more$/);
    }
  });

  it("does not say that the money is still held when it is not", () => {
    const terms = asRow(own["terms"]);
    const reserved = { bond_state: "reserved", state: "activated" };
    const held = { ...terms, bond: { ...bondOf(own), hold_id: 3 } };
    expect(lines({ ...reserved, terms: held }).join()).toContain(", reserved;");
    expect(lines(reserved).join()).toContain(", not held any more;");
    expect(lines({ ...reserved, terms: held, state: "resolved" }).join()).toContain(", not held any more;");
    expect(lines({ ...reserved, terms: null })).toContain("Bond: reserved.");
  });

  it("tells the times of the window without saying that the operation runs", () => {
    const at = (now: number) => operationRows({ rows: [notices()[0]!] }, { ...campaign, now_ic: now }, null)![0]!.lines[1];
    const { opens_ic: opens, closes_ic: closes } = notices()[0]! as Record<string, number>;
    expect(at(opens! + 1)).toBe("Its window was set to open before now, and is set to close in 23h59m (IC).");
    expect(at(closes!)).toBe("Its window was set to close before now.");
  });

  it("says that an operation has stopped, who else reads the notice, and guesses nothing", () => {
    expect(lines({ paused_text: "unfunded" })).toContain("It has stopped, and staff know of it: unfunded.");
    const other_readers = [{ kind: "object", id: "#9", name: null }];
    expect(lines({ terms: { ...asRow(own["terms"]), other_readers } }).join()).toContain("without the declarer's name; and #9.");
    const [bare] = operationRows({ rows: [{}] }, {}, null)!;
    expect(bare).toMatchObject({ title: "Operation #unknown — unknown", acts: [] });
    const [plan] = operationRows({ rows: [{ lens: "plan" }] }, {}, null)!;
    expect(plan!.lines).toContain("Whether it has stopped is unknown.");
    expect(plan!.lines).toContain("Bond: unknown.");
    expect(plan!.acts.every((act) => act.disabled)).toBe(true);
    expect(operationRows({}, {}, null)).toBeNull();
    expect(NO_OPERATIONS).toBe("You know of no declared operation.");
  });

  it("offers for change only what the player declared and what is not over", () => {
    expect(changeable(data({ rows: [{ ...own, state: "resolved" }, others, ...notices()] }))).toMatchObject({ rows: [], hint: "You have no operation to change" });
    expect(changeable({ state: "loading" }).hint).toBe("Not read yet");
    expect(TERM_CHOICES.rows).toHaveLength(16);
    // One that is over meanwhile is no choice any more.
    expect(changeCard({ rows: [] }, { operation: "1", field: "bond", value: "1:5", unit: "" }).acts.every((act) => act.disabled)).toBe(true);
  });

  it("declares by the gate of the header, and has no limit for staff", () => {
    const why = "Wait before declaring another.";
    expect(declareCard({ ...campaign, can_declare: false, declare_blocked_text: why }, "x").acts[0]).toMatchObject({ command: null, reason: why });
    expect(declareCard({ ...campaign, max_live: null }, "x").lines).toEqual([`Yours that are not over: ${campaign["live_count"]}.`]);
    expect(declareCard(campaign, "a = b").acts[0]).toMatchObject({ command: null, reason: "Say what the operation is for, without the sign =." });
    // Somebody else's with the same words does not say that it was taken.
    expect(declaredAs(`@op/declare ${own["objective"]}`, { rows: [others] })).toEqual([]);
    expect(declaredAs(`@op/declare ${own["objective"]}`, { rows: listOf([own]) })).toEqual([String(own["id"])]);
  });
});
