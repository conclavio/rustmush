// @vitest-environment jsdom
// The vaults, the cargo of a lost ship, and the lists to choose from (doc 53 unit CL.54a) against the server's own
// samples. Numbers and names are read from the samples, because they are written anew.

import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS, type SectionView } from "$lib/stores/portFeeds.svelte";
import { lostCargoCards, NO_LOST_CARGO, NO_VAULTS, saleChoices, vaultCards, vaultChoices } from "$lib/tacsim/vaults";

type Row = Record<string, unknown>;
type List = { rows: Row[]; total?: number | null; truncated?: boolean; record_unreadable?: boolean };

let server: RecordedServer;
/** The sample of the owner of a lost ship, and its rows. */
let finance: Record<string, unknown>;
let [ship, locker, cargo]: Row[] = [];
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  finance = server.frames["port.finance"]!;
  const lost = sample("port_finance_lost_ship.json");
  Object.assign(finance, { vaults: lost["vaults"], lots: lost["lots"] });
  ship = list("vaults").rows.find((row) => row["kind"] === "lost_ship")!;
  locker = list("vaults").rows.find((row) => row["kind"] === "locker")!;
  cargo = list("lots").rows[0]!;
});
afterEach(() => vi.useRealTimers());

const list = (section: string) => finance[section] as List;
const pass = async () => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const text = (of: HTMLElement) => of.textContent!.replace(/\s+/g, " ");
const card = (title: string) => screen.getByRole("group", { name: (name) => name.startsWith(title) });
const button = (of: HTMLElement, name: string) => within(of).getByRole<HTMLButtonElement>("button", { name });
const press = async (of: HTMLElement, name: string) => {
  await fireEvent.click(button(of, name));
  await tick();
};
const open = async (kind: "coop" | "trade" = "coop") => {
  server.app.tacsim.openModal(kind);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await pass();
  server.asked.length = 0;
};
const walkTo = (id: string) =>
  server.deliver("room", { id, name: "Arrivals", desc: "", zone: null, exits: [], contents: [] });
const change = async (...sections: string[]) => {
  server.change(...sections.map((name) => `port.finance/${name}`));
  await pass();
};
const what = (lot: Row) => `${lot["quantity"]} × ${lot["good_label"]}, grade ${lot["grade"]}`;
const vault = (row: Row) => card(`#${row["vault_id"]} ${row["vault_name"]}`);

describe("the vaults", () => {
  it("open without a command, and say what each one is and where the lost ship was last seen", async () => {
    await open();
    const lost = vault(ship!);
    expect(lost.getAttribute("aria-label")).toBe(`#${ship!["vault_id"]} ${ship!["vault_name"]} — the hold of the ${ship!["hull_name"]}, which is lost`);
    expect(text(lost)).toContain(`She was last seen at ${(ship!["last_seen"] as Row)["place_name"]}.`);
    expect(vault(locker!).getAttribute("aria-label")).toMatch(/ — a locker$/);
    expect(text(vault(locker!))).toContain("No goods lie in it.");
    expect(server.commands).toEqual([]);
  });

  it("have no Close button when they stay, and give the reason", async () => {
    Object.assign(locker!, { has_goods: true });
    await open();
    expect(within(vault(locker!)).queryByRole("button", { name: "Close" })).toBeNull();
    expect(text(vault(locker!))).toContain(locker!["close_blocked_text"] as string);
    expect(text(vault(locker!))).toContain("Goods lie in it.");
  });

  it("are closed on the second press, which names the vault, and once", async () => {
    Object.assign(locker!, { can_close: true, close_blocked_text: null });
    await open();
    await press(vault(locker!), "Close");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`closes the vault ${locker!["vault_name"]} (#${locker!["vault_id"]}) for good`);
    await press(vault(locker!), "Confirm Close");
    expect(server.commands).toEqual([`@vault/close #${locker!["vault_id"]}`]);
    expect(within(vault(locker!)).getByRole<HTMLButtonElement>("button", { name: /^Sent/ }).disabled).toBe(true);
    await pass();
    expect(server.asked.flatMap(({ params }) => params["sections"])).toEqual(expect.arrayContaining(["vaults", "lots"]));
  });

  it("hand out a thing by its own gate", async () => {
    const thing = (locker!["objects"] as List).rows[0]!;
    const label = `Withdraw ${thing["object_name"]} (${thing["object_id"]})`;
    await open();
    await press(vault(locker!), label);
    expect(server.commands).toEqual([`@vault/withdraw ${thing["object_id"]}=#${locker!["vault_id"]}`]);
    Object.assign(thing, { can_withdraw: false, withdraw_blocked_text: "Not from here." });
    await change("vaults");
    expect(button(vault(locker!), label).disabled).toBe(true);
    expect(text(vault(locker!))).toContain(`${label}: Not from here.`);
  });

  it("show the pool ledger and the reservations as the server says them", async () => {
    await open();
    await press(vault(locker!), "Pool Ledger");
    await press(vault(locker!), "Reservations");
    const id = locker!["vault_id"];
    expect(server.commands).toEqual([`@inv/show ${id}`, `@inv/reservations ${id}`]);
    server.deliver("sys", [{ text: "  metals — 2 held reservation(s)" }]);
    await tick();
    expect(text(document.body)).toContain("metals — 2 held reservation(s)");
  });

  it("call nothing empty, whole or known that the server did not say", () => {
    expect(vaultCards({ rows: [{ vault_id: 4 }] })![0]).toMatchObject({
      title: "#4 unknown, of unknown — unknown",
      lines: ["Whether it is frozen is unknown.", "Whether goods lie in it is unknown.", "Whether anything else lies in it is unknown."],
      acts: [{ label: "Close", disabled: true, reason: "The server did not say whether you can." }],
    });
    const [unread] = vaultCards({ rows: [{ ...ship, has_goods: null, objects: null, last_seen: null, status: "frozen" }] })!;
    expect(unread!.lines).toEqual([
      "Staff have frozen it: nothing goes in or out.",
      "You may not know where she was last seen.",
      "Whether goods lie in it cannot be read.",
      "Only what lies there as a lot can be brought in. The lots are in the list below.",
      "Whether anything else lies in it cannot be read.",
      ship!["close_blocked_text"],
    ]);
    const [cut] = vaultCards({ rows: [{ ...locker, objects: { ...(locker!["objects"] as List), total: 30, truncated: true } }] })!;
    expect(cut!.lines).toContain("29 more not shown.");
    const [theirs] = vaultCards({ rows: [{ ...locker, is_personal: false, organization_name: "Kestrel" }] })!;
    expect(theirs!.title).toContain(", of Kestrel — a locker");
    expect(vaultCards(undefined)).toBeNull();
  });

  it("say so when there is none", async () => {
    Object.assign(list("vaults"), { rows: [], total: 0 });
    await open();
    expect(text(screen.getByLabelText("vaults"))).toContain(NO_VAULTS);
  });
});

describe("the cargo of a lost ship", () => {
  const into = () => (cargo!["recover_into"] as Row[])[0]!;
  const label = () => `Bring into ${into()["vault_name"]} (#${into()["vault_id"]})`;

  it("is brought in from the list, on the second press, with no number typed", async () => {
    await open();
    const lot = () => screen.getAllByRole("group", { name: what(cargo!) })[0]!;
    expect(text(lot())).toContain(`${cargo!["lot"]}, aboard the ${ship!["hull_name"]}.`);
    await press(lot(), label());
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`brings ${what(cargo!)}, into ${into()["vault_name"]} (#${into()["vault_id"]})`);
    await press(lot(), `Confirm ${label()}`);
    const number = (cargo!["lost_ship_id"] as string).slice(1);
    expect(server.commands).toEqual([`@salvage/recover ${number}/${cargo!["vault_id"]}/${cargo!["lot"]}=${into()["vault_id"]}`]);
  });

  it("is asked for again when the player comes to another room, and not for the same one", async () => {
    walkTo("#1");
    await open();
    await pass();
    server.asked.length = 0;
    walkTo("#1");
    await pass();
    expect(server.asked).toEqual([]);
    Object.assign(cargo!, { can_recover: false, recover_into: [], recover_blocked_text: "You stand at no port." });
    walkTo("#2");
    await pass();
    expect(server.asked.flatMap(({ params }) => params["sections"])).toEqual(expect.arrayContaining(["vaults", "lots"]));
    const lot = screen.getAllByRole("group", { name: what(cargo!) })[0]!;
    expect(button(lot, "Bring In").disabled).toBe(true);
    expect(text(lot)).toContain("Bring In: You stand at no port.");
  });

  it("has a button for each vault, none for a lot elsewhere, and none that the server did not name", () => {
    const vaults = [into(), { vault_id: 9, vault_name: "hold" }];
    const [two] = lostCargoCards({ rows: [{ ...cargo, recover_into: vaults }] }, null)!;
    expect(two!.acts.map((act) => act.label)).toEqual([label(), "Bring into hold (#9)"]);
    expect(two!.lines[0]).toContain(`aboard a lost ship (${cargo!["lost_ship_id"]})`);
    const [none] = lostCargoCards({ rows: [{ ...cargo, recover_into: undefined }] }, null)!;
    expect(none!.acts).toMatchObject([{ label: "Bring In", disabled: true, reason: "The server did not say where it can go." }]);
    expect(lostCargoCards({ rows: [{ ...cargo, lost_ship_id: null }] }, null)).toEqual([]);
    expect(lostCargoCards(undefined, null)).toBeNull();
  });

  it("says so when none lies there", async () => {
    Object.assign(list("lots"), { rows: [], total: 0 });
    await open();
    expect(text(screen.getByLabelText("vaults"))).toContain(NO_LOST_CARGO);
  });
});

describe("the lists to choose from", () => {
  const data = (section: unknown): SectionView => ({ state: "data", data: section, frame: {}, old: false, trouble: null });

  it("offers the vaults to put a thing into, and forgets one that is gone", async () => {
    await open();
    const box = () => screen.getByLabelText<HTMLSelectElement>("vault to put it into");
    const deposit = () => screen.getByRole<HTMLButtonElement>("button", { name: "Deposit -> Vault" });
    await fireEvent.input(screen.getByPlaceholderText("Obj/Hull #"), { target: { value: "55" } });
    await fireEvent.change(box(), { target: { value: String(locker!["vault_id"]) } });
    await fireEvent.click(deposit());
    expect(server.commands).toEqual([`@vault/deposit #55=#${locker!["vault_id"]}`]);
    Object.assign(list("vaults"), { rows: [ship], total: 1 });
    await change("vaults");
    expect(box().value).toBe("");
    expect(deposit().disabled).toBe(true);
  });

  it("leaves out a frozen vault, and does not call an unread list empty", () => {
    const { rows } = vaultChoices(data({ rows: [{ ...ship, status: "frozen" }, locker] }));
    expect(rows).toEqual([{ value: String(locker!["vault_id"]), label: `${locker!["vault_name"]} (#${locker!["vault_id"]})` }]);
    expect(vaultChoices({ state: "loading" }).hint).toBe("Not read yet");
    expect(vaultChoices({ state: "no_answer" }).hint).toBe("It could not be read");
    expect(vaultChoices(data({ rows: [], total: null, record_unreadable: true })).hint).toBe("It could not be read");
    expect(vaultChoices(data({ rows: [], total: 0 })).hint).toBe("You have no vault");
    expect(vaultChoices(data({ rows: [locker], total: 3, truncated: true })).more).toBe("2 more not shown.");
  });

  const asset = () => (sample("port_finance_assets.json")["assets"] as List).rows[0]!;

  it("offers for sale the lots that no listing holds, and what can be sold by its title", () => {
    const thing = asset();
    const assets = data({ rows: [{ ...thing, kind: "ship", is_personal: true }, { ...thing, object_id: "#2", kind: "core" }] });
    const { rows } = saleChoices(data({ rows: [cargo, { ...cargo, lot: "lot#00000000000000ff", is_listed: true }] }), assets);
    expect(rows).toEqual([
      { value: cargo!["lot"], seller: "", label: `${what(cargo!)}, in ${cargo!["vault_name"]}` },
      { value: thing["object_id"], seller: "", label: `${thing["object_name"]} (${thing["object_id"]})` },
    ]);
  });

  it("offers no ship that is lent, given up or frozen, and nothing whose owner is not known", () => {
    const own: Row = { ...asset(), kind: "ship" };
    const lent = { ...own, is_personal: false, encumbrances: null };
    const kestrel = { kind: "organization", id: 4, name: "Kestrel" };
    const assets = [
      { ...lent, object_id: "#91" },
      { ...lent, object_id: "#92", owner: kestrel },
      { ...own, object_id: "#93", lifecycle: "abandoned" },
      { ...own, object_id: "#94", is_frozen: true },
    ];
    const lots = [{ ...cargo, is_personal: undefined }, { ...cargo, is_personal: false, organization_id: null }];
    expect(saleChoices(data({ rows: lots }), data({ rows: assets }))).toMatchObject({ rows: [], hint: "You have nothing to sell" });
    const [theirs] = saleChoices(data({ rows: [] }), data({ rows: [{ ...own, is_personal: false, owner: kestrel }] })).rows;
    expect(theirs).toEqual({ value: own["object_id"], seller: "#4", label: `${own["object_name"]} (${own["object_id"]}), of Kestrel` });
  });

  it("sells an organization's lot in the name of the organization, which the first press says", async () => {
    Object.assign(cargo!, { is_personal: false, organization_id: 4, organization_name: "Kestrel", is_listed: false });
    await open("trade");
    await fireEvent.click(screen.getByRole("button", { name: "Post Listing" }));
    await pass();
    await fireEvent.change(screen.getByLabelText("what to list"), { target: { value: cargo!["lot"] as string } });
    const form = screen.getByLabelText("post personal market listing");
    await press(form, "Post Ask");
    expect(server.commands).toEqual([]);
    expect(text(document.body)).toContain(`sells ${what(cargo!)}, in ${cargo!["vault_name"]}, of Kestrel, and pays a listing fee of`);
    await press(form, "Confirm Ask");
    expect(server.commands).toEqual([`+market/post ${cargo!["lot"]} price=25000 days=7 as=#4`]);
  });
});
