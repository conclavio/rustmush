// @vitest-environment jsdom
// The assets and the unit grants (doc 53 unit CL.54b) against the server's own samples. Numbers and names are read from
// the samples, because they are written anew.

import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { ANSWER_MS, GATHER_MS, type SectionView } from "$lib/stores/portFeeds.svelte";
import {
  assetCards,
  checkUnits,
  GRANT_LANDS_MS,
  grantCards,
  lendCard,
  lendChoices,
  lendUses,
  NO_ASSETS,
  NO_GRANTS,
  takesReturnOnly,
} from "$lib/tacsim/assets";

type Row = Record<string, unknown>;
type List = { rows: Row[]; total?: number | null; truncated?: boolean };
type Grants = List & { can_lend: List | null };

let server: RecordedServer;
let finance: Row;
let fleet: Row;
/** The thing of the sample that is lent, reported stolen and owed on. */
let asset: Row;
let grants: Grants;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  finance = server.frames["port.finance"]!;
  const held = sample("port_finance_assets.json");
  Object.assign(finance, { assets: held["assets"], now_utc: held["now_utc"] });
  asset = (finance["assets"] as List).rows[0]!;
  fleet = server.frames["port.fleet"]!;
  const lent = sample("port_fleet_grants.json");
  Object.assign(fleet, { unit_grants: lent["unit_grants"], now_utc: lent["now_utc"] });
  grants = fleet["unit_grants"] as Grants;
});
afterEach(() => vi.useRealTimers());

const pass = async (ms = 0) => {
  await tick();
  vi.advanceTimersByTime(ms || GATHER_MS + LATENCY_MS);
  await tick();
};
const text = (of: HTMLElement) => of.textContent!.replace(/\s+/g, " ");
const card = (title: string) => screen.getByRole("group", { name: (name) => name.startsWith(title) });
const button = (of: HTMLElement, name: string) => within(of).getByRole<HTMLButtonElement>("button", { name });
const press = async (of: HTMLElement, name: string) => {
  await fireEvent.click(button(of, name));
  await tick();
};
const type = async (of: HTMLElement, label: string, value: string) => {
  await fireEvent.input(within(of).getByLabelText(label), { target: { value } });
  await tick();
};
const choose = async (label: string, value: string) => {
  await fireEvent.change(screen.getByLabelText(label), { target: { value } });
  await tick();
};
const open = async () => {
  server.app.tacsim.openModal("coop");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await pass();
  server.asked.length = 0;
};
const walkTo = (id: string) => server.deliver("room", { id, name: "Arrivals", desc: "", zone: null, exits: [], contents: [] });
const askedFor = (section: string) => server.asked.filter(({ params }) => (params["sections"] as string[]).includes(section)).length;
const data = (section: unknown, frame: Row = {}): SectionView => ({ state: "data", data: section, frame, old: false, trouble: null });
const named = (row: Row, what = "object") => `${row[`${what}_name`]} (${row[`${what}_id`]})`;
const person = (who: unknown) => (who as Row)["name"] as string;

describe("the assets", () => {
  const thing = () => card(named(asset));

  it("open without a command, late in a long list of titles or only on loan alike, and say who has a thing and who has a claim on it", async () => {
    const lent: Row = { ...asset, object_id: "#77", object_name: "Kestrel", kind: "ship", is_personal: false, encumbrances: null };
    (finance["assets"] as List).rows.push(lent);
    await open();
    expect(server.commands).toEqual([]);
    const { to, purpose } = asset["assignment"] as Row;
    expect(text(thing())).toContain(`${person(to)} has it on loan, for "${purpose}". The loan is meant to end in `);
    expect(text(thing())).toContain("and stays until the owner takes it back.");
    const [lien, dispute] = asset["encumbrances"] as Row[];
    expect(text(thing())).toContain(`${asset["encumbrance_count"]} claims stand on it.`);
    expect(text(thing())).toContain(`Claim: it stands for ${lien!["amount_text"]} owed to ${person(lien!["to"])}.`);
    expect(text(thing())).toContain(`Claim: ${person(dispute!["to"])} says that it is theirs, for the reason "${dispute!["reason"]}".`);
    const stolen = asset["stolen"] as Row;
    expect(text(thing())).toContain(`${person(stolen["reported_by"])} reported it stolen (${stolen["visibility"]}): ${stolen["reason"]}.`);
    const ship = card("Kestrel (#77)");
    expect(ship.getAttribute("aria-label")).toBe(`Kestrel (#77), of ${person(asset["owner"])} — a ship`);
    expect(text(ship)).toContain("What they are is told to those who act for its owner.");
    expect(text(ship)).not.toContain(lien!["amount_text"] as string);
  });

  it("have the three acts of Q-53-38 and no other", async () => {
    await open();
    const [into] = asset["deposit_into"] as Row[];
    const names = within(screen.getByLabelText("assets")).getAllByRole("button").map((one) => one.textContent!.trim());
    expect(names).toEqual(["Refresh Assets", "Assign", "Unassign", `Put into ${into!["vault_name"]} (#${into!["vault_id"]})`]);
  });

  it("are lent to whom the player names, and one that somebody has only on the second press", async () => {
    Object.assign(asset, { assignment: null, can_unassign: null });
    await open();
    expect(within(thing()).queryByRole("button", { name: "Unassign" })).toBeNull();
    expect(button(thing(), "Assign").disabled).toBe(true);
    expect(text(thing())).toContain("Assign: Give the one who is to have it, as #number, a name without spaces, or org:name.");
    await type(thing(), "who has it on loan", "#88");
    await type(thing(), "what the loan is for", "the night watch");
    await press(thing(), "Assign");
    expect(server.commands).toEqual([`@asset/assign ${asset["object_id"]}=#88 the night watch`]);
    // It goes out once, until the list has been read again.
    await fireEvent.click(within(thing()).getByRole("button", { name: /^Sent/ }));
    expect(server.commands).toHaveLength(1);
    Object.assign(asset, { assignment: { to: { kind: "object", id: "#88", name: "Vale" }, purpose: "", until_utc: null }, can_unassign: true });
    await pass();
    expect(text(thing())).toContain("Vale has it on loan. The loan stays until the owner takes it back.");
    await type(thing(), "who has it on loan", "org:kestrel");
    await press(thing(), "Assign");
    expect(server.commands).toHaveLength(1);
    expect(text(document.body)).toContain(`takes ${named(asset)} from Vale and lends it to org:kestrel`);
  });

  it("are taken back on the second press, and once", async () => {
    await open();
    await press(thing(), "Unassign");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`takes ${named(asset)} back from ${person((asset["assignment"] as Row)["to"])}`);
    await press(thing(), "Confirm Unassign");
    await fireEvent.click(within(thing()).getByRole("button", { name: /^Sent/ }));
    expect(server.commands).toEqual([`@asset/unassign ${asset["object_id"]}`]);
  });

  it("have no boxes to lend from when the server says no, and give its reason", async () => {
    Object.assign(asset, { can_assign: false, assign_blocked_text: "Not yours to lend.", can_deposit: false, deposit_into: [], deposit_blocked_text: "Not at hand." });
    await open();
    expect(within(thing()).queryByLabelText("who has it on loan")).toBeNull();
    expect(text(thing())).toContain("Assign: Not yours to lend.");
    expect(button(thing(), "Deposit").disabled).toBe(true);
    expect(text(thing())).toContain("Deposit: Not at hand.");
  });

  it("go into the vault that the contract of another party names, on the second press and with no number typed", async () => {
    const [own] = asset["deposit_into"] as Row[];
    asset["deposit_into"] = [own, { vault_id: 9, vault_name: null, contract_id: 5 }];
    await open();
    const label = "Hand over into the vault of contract #5 (#9)";
    await press(thing(), label);
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`hands ${named(asset)} over into the vault of contract #5 (#9), which is not yours`);
    await press(thing(), `Confirm ${label}`);
    expect(server.commands).toEqual([`@vault/deposit ${asset["object_id"]}=#9`]);
    await pass();
    expect([askedFor("assets"), askedFor("vaults")]).toEqual([1, 1]);
    await press(thing(), `Put into ${own!["vault_name"]} (#${own!["vault_id"]})`);
    expect(server.commands[1]).toBe(`@vault/deposit ${asset["object_id"]}=#${own!["vault_id"]}`);
  });

  it("are asked for again when the player comes to another room, and when a vault or a contract changes", async () => {
    walkTo("#1");
    await open();
    await pass();
    for (const act of [() => walkTo("#2"), () => server.change("port.finance/vaults"), () => server.change("port.finance/contracts")]) {
      server.asked.length = 0;
      act();
      await pass();
      await pass();
      expect(askedFor("assets")).toBe(1);
    }
    server.asked.length = 0;
    walkTo("#2");
    server.change("port.finance/coop");
    await pass();
    expect(askedFor("assets")).toBe(0);
  });

  it("are asked for again in another room also when the vaults cannot be shown", async () => {
    finance["vaults"] = null;
    await open();
    walkTo("#2");
    await pass();
    expect(askedFor("assets")).toBe(1);
  });

  it("call nothing free, clear or known that the server did not say", () => {
    expect(assetCards({ rows: [{ object_id: "#4" }] }, {})![0]).toMatchObject({
      title: "unknown (#4), of unknown — unknown",
      lines: [
        "Whether its owner gave it up is unknown.",
        "Whether it is frozen is unknown.",
        "Whether somebody has it on loan is unknown.",
        "Whether it is reported stolen is unknown.",
        "How many claims stand on it is unknown.",
      ],
    });
    const quiet = { ...asset, assignment: null, stolen: null, encumbrance_count: 0, encumbrances: [] };
    expect(assetCards({ rows: [quiet] }, {})![0]!.lines).toEqual([]);
    const [bad] = assetCards({ rows: [{ ...quiet, lifecycle: "abandoned", is_frozen: true, deposit_into: undefined }] }, {})!;
    expect(bad!.lines).toEqual(["Its owner gave it up.", "It is frozen: nothing can be done with its title."]);
    expect(bad!.acts.at(-1)).toMatchObject({ label: "Deposit", disabled: true, reason: "The server did not say where it can go." });
    const claims = ["lease", "collateral", "other"].map((kind) => ({ kind, to: { kind: "organization", id: null, name: null }, contract_id: 7 }));
    const [one] = assetCards({ rows: [{ ...quiet, encumbrance_count: 1, encumbrances: claims }] }, {})!;
    expect(one!.lines).toEqual([
      "1 claim stands on it. While one does, nobody can transfer it, give it up or write it off.",
      "Claim: somebody who is not named to you leases it out under contract #7.",
      "Claim: it is pledged under contract #7.",
      "Claim: what it is about is unknown.",
    ]);
    expect(assetCards(undefined, {})).toBeNull();
  });
});

describe("the unit grants", () => {
  const offer = () => grants.can_lend!.rows[0]!;
  const parent = () => grants.rows.find((row) => row["grant_id"] === offer()["parent_id"])!;
  const own = () => grants.rows.find((row) => row["can_revoke"] === true)!;
  const desk = () => screen.getByLabelText("unit grants");
  const unitIn = (grant: Row) => named((grant["units"] as Row[])[0]!, "unit");
  const lend = async (who: string) => {
    await choose("unit to lend", `${offer()["unit_id"]} ${offer()["parent_id"]}`);
    await choose("use to lend it for", "unit.operate_crew");
    await type(desk(), "person who gets it", who);
  };

  it("say who gave what to whom, and until when", async () => {
    await open();
    const row = card(`Grant #${own()["grant_id"]}: Operate Crew — ${unitIn(own())}`);
    expect(text(row)).toContain(`${person(own()["given_by"])} gave it to ${person(own()["given_to"])}.`);
    expect(text(row)).toContain("It ends in ");
    expect(text(card(`Grant #${parent()["grant_id"]}:`))).toContain("Whoever has it may lend it on.");
    expect(text(desk())).toContain("An organization can let you use its ship or rig without a grant");
    expect(server.commands).toEqual([]);
  });

  it("lend a rented rig to a hired person with the number of the grant that it rests on", async () => {
    await open();
    expect(text(desk())).toContain("Lend: Choose what to lend.");
    await lend("");
    expect(text(desk())).toContain("Lend: Give the number of the person who gets it.");
    await lend("#833");
    // The grant of the rig does not say return-only, so a loan of it cannot either.
    expect(within(desk()).queryByLabelText("May bring it back after the end")).toBeNull();
    const form = card("Lend a ship or a rig");
    await press(form, "Lend");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toMatch(
      new RegExp(`lends .*${offer()["unit_id"]}\\) to #833 for Operate Crew, until you revoke it or grant #${offer()["parent_id"]} ends in `),
    );
    await press(form, "Confirm Lend");
    expect(server.commands).toEqual([`@unitgrant/issue ${offer()["unit_id"]}=#833 operate_crew parent=${offer()["parent_id"]}`]);
    // Nothing tells of the new grant, so the list is asked for again when it has landed.
    await pass();
    server.asked.length = 0;
    await pass(GRANT_LANDS_MS);
    await pass();
    expect(askedFor("unit_grants")).toBe(1);
  });

  it("lend what is the player's own without a parent, and what a grant allows alone", () => {
    const form = { unit: "#5", use: "unit.deploy", who: "88", delegate: true, returnOnly: true };
    const mine = { rows: [], can_lend: { rows: [{ unit_id: "#5", unit_name: "Lark", capabilities: ["unit.deploy"], parent_id: null }] } };
    const act = lendCard(mine, {}, form).acts[0]!;
    expect(act.command).toBe("@unitgrant/issue #5=#88 deploy delegate return-only");
    expect(act.names).toBe("lends Lark (#5) to #88 for Deploy Unit, until you revoke it, and they may lend it on");
    expect(takesReturnOnly(mine, "#5")).toBe(true);
    const key = `${offer()["unit_id"]} ${offer()["parent_id"]}`;
    const rented = { ...form, unit: key, use: "unit.operate_crew" };
    expect(lendCard(grants, {}, rented).acts[0]!.command).not.toContain("return-only");
    parent()["is_return_only"] = true;
    expect(lendCard(grants, {}, rented).acts[0]!.command).toMatch(/ return-only$/);
    expect(lendCard(grants, {}, { ...rented, use: "unit.deploy" }).acts[0]).toMatchObject({ disabled: true, reason: "Choose what for." });
    expect(lendUses(data(grants), key).rows.map((use) => use.value)).toEqual(offer()["capabilities"]);
    const [unsaid] = lendCard({ can_lend: { rows: [{ ...offer(), parent_id: undefined }] } }, {}, { ...rented, unit: `${offer()["unit_id"]} unknown` }).acts;
    expect(unsaid).toMatchObject({ disabled: true, reason: "The server did not say all of its terms." });
  });

  it("are revoked on the second press, by the giver alone", async () => {
    await open();
    const mine = card(`Grant #${own()["grant_id"]}:`);
    await press(mine, "Revoke");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`takes back from ${person(own()["given_to"])}: Operate Crew, on ${unitIn(own())}`);
    await press(mine, "Confirm Revoke");
    expect(server.commands).toEqual([`@unitgrant/revoke ${own()["grant_id"]}`]);
    const theirs = card(`Grant #${parent()["grant_id"]}:`);
    expect(button(theirs, "Revoke").disabled).toBe(true);
    expect(text(theirs)).toContain(parent()["revoke_blocked_text"] as string);
  });

  it("ask the game about a unit and a use on a press, and show its sentence as it came", async () => {
    await open();
    const row = screen.getByLabelText("check access");
    expect(button(row, "Check Access").disabled).toBe(true);
    await choose("unit to check", offer()["unit_id"] as string);
    await choose("use to check", "unit.maintain_refit");
    await press(row, "Check Access");
    expect(server.commands).toEqual([`@unitgrant/check ${offer()["unit_id"]}=maintain_refit`]);
    server.deliver("sys", [{ text: "Unit permission is unavailable." }]);
    await tick();
    expect(text(document.body)).toContain("Unit permission is unavailable.");
  });

  it("offer each ship and rig once to ask about: the player's, one that they crew, and one that a grant names", () => {
    const hulls = { rows: [{ hull_id: "#6", hull_name: "Moth" }, { hull_id: "#5", hull_name: "Lark" }] };
    const things = { rows: [{ ...asset, object_id: "#5", object_name: "Lark", kind: "ship" }, asset] };
    expect(checkUnits(data(things), data(hulls), data(grants)).rows.map((row) => row.value)).toEqual(["#5", "#6", offer()["unit_id"]]);
    expect(checkUnits(data({ rows: [] }), data({ rows: [] }), data({ rows: [] })).hint).toBe("You have no ship and no rig");
    expect(checkUnits(data({ rows: [] }), { state: "no_answer" }, data({ rows: [] })).hint).toBe("It could not be read");
  });

  it("are asked for again when one has ended", async () => {
    await open();
    const now = fleet["now_utc"] as number;
    const first = Math.min(...grants.rows.map((row) => row["until_utc"] as number)) - now;
    expect(first * 1_000).toBeGreaterThan(ANSWER_MS);
    await pass((first + 30) * 1_000);
    server.asked.length = 0;
    await pass(60_000);
    await pass();
    expect(askedFor("unit_grants")).toBe(1);
  });

  it("call nothing endless, empty or known that the server did not say", () => {
    const [unknown] = grantCards({ rows: [{ grant_id: 4 }] }, {})!;
    expect(unknown).toMatchObject({ title: "Grant #4: unknown — unknown", lines: ["unknown gave it to unknown.", "It ends at an unknown time."] });
    const base = own();
    const lines = (row: Row) => grantCards({ rows: [{ ...base, ...row }] }, {})![0]!;
    expect(lines({ is_expired: true, is_return_only: true }).lines.slice(1)).toEqual([
      "It has ended, and allows nothing any more.",
      "The unit may be brought back after it has ended.",
    ]);
    expect(lines({ until_utc: null }).lines[1]).toBe("It has no end of its own.");
    expect(lines({ capability: "unit.transfer_abandon_title" }).title).toContain(": transfer abandon title — ");
    expect(lines({ given_to: { kind: "mission_leader", id: 8, name: null } }).lines[0]).toContain("gave it to whoever leads mission #8.");
    const every = { units: null, every_unit_of: { kind: "organization", id: 4, name: "Kestrel" }, except_units: base["units"] };
    expect(lines(every).title).toContain(`every unit of Kestrel but ${unitIn(base)}`);
    expect(grantCards(undefined, {})).toBeNull();
    expect(lendChoices(data({ rows: [], can_lend: null })).hint).toBe("It could not be read");
    expect(lendChoices(data({ rows: [], can_lend: { rows: [] } })).hint).toBe("You have nothing to lend now");
  });

  it("say so when there is none", async () => {
    Object.assign(grants, { rows: [], total: 0 });
    Object.assign(finance["assets"] as List, { rows: [], total: 0 });
    await open();
    expect(text(desk())).toContain(NO_GRANTS);
    expect(text(screen.getByLabelText("assets"))).toContain(NO_ASSETS);
  });
});
