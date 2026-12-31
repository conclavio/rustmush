// @vitest-environment jsdom
// The trade window and the goods of a quest: what "Sell All" leaves aboard, the rows of a person, and a run whose ship is
// elsewhere.
import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";

type Json = Record<string, unknown>;

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const trade = () => server.frames["port.trade"]!;
const ship = () => trade()["ship"] as Json;
const stowage = () => ship()["stowage"] as Json;
const text = (at: Element | null = document.body) => at?.textContent?.replace(/\s+/g, " ").trim() ?? "";
const pass = async (times = 1) => {
  for (let i = 0; i < times; i += 1) {
    await tick();
    vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
    await tick();
  }
};
async function open(component: typeof TacsimPortModals | typeof QuestTrackerPanel = TacsimPortModals) {
  server.app.tacsim.openModal("trade", null);
  render(component, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await pass(4);
}

function hold(...lots: [good: string, label: string, bid: number | null, more?: Json, party?: string][]) {
  const [metals] = stowage()["items"] as Json[];
  stowage()["items"] = lots.map(([good, label, listing, more = {}, party]) => ({
    ...metals, good, label, qty: 10, movable_qty: 10, total_mass_kg: 10_000,
    bid_here: listing === null ? null : { listing, qty: 200, unit_price_minor: 10_000, net_unit_minor: 10_000, price_text: "100.00cr", ...(party ? { party } : {}) },
    ...more,
  }));
}

/** A run of metals from Ceres to Stickney, of which the server has counted ten. */
function run(progress: Json = { have: 10, need: 60, pending: 0, stage: "buy" }) {
  server.app.quests.applyFrame({
    active: [{
      key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "Metals Down the Corridor", next_step: "Haul metals",
      checkpoints: [{
        id: "deliver", title: "Haul metals", instructions: "", room_entry: "room.p07_receiving", room_name: "", checked: false, live_ready: false, progress,
        objective: { kind: "trade", origin: "ceres", destination: "stickney", commodity: "metals", quantity: 60 },
      }],
    }],
  });
}

it("leaves aboard what the quest sells at another port, and what is sold by itself, and says so beside the button", async () => {
  hold(
    ["metals", "metal concentrate", 1],
    ["carbon_ore", "carbon ore, run-of-mine", 2],
    ["volatiles", "water ice", 3],
    ["ammo_ball_762", "7.62 ball", 4, { unit: "box" }],
    ["tacsim.part.plant.light_mk1", "light plant", 5, { unit: "each", movable_qty: 0 }],
  );
  run();
  await open();
  const strip = screen.getByLabelText("sell cargo payday");
  // Twice ten tonnes at 100 cr, and no more than what goes.
  screen.getByRole("button", { name: "Sell All 2 Lots (+2000cr)" }).click();
  await tick();
  expect(server.commands).toEqual([]);
  expect(text(screen.getByLabelText("what stays aboard"))).toBe(
    '"Sell All" leaves metal concentrate: for the quest; 7.62 ball: munitions are sold by themselves; light plant: sold one at a time',
  );
  expect([...strip.querySelectorAll(".qbtn-gold")].map(text)).toEqual([
    "Sell 10 t carbon ore, run-of-mine (+1000.00cr)",
    "Sell 10 t water ice (+1000.00cr)",
    "Sell 10 t metal concentrate (+1000.00cr)",
    "Sell 10 boxes 7.62 ball (+1000.00cr)",
    "Sell 1 light plant (+100.00cr)",
  ]);
  screen.getByRole("button", { name: "Confirm Sell All (2)" }).click();
  await pass(3);
  expect(server.commands[0]).toBe("+market/sell 2=all");
  expect(server.commands.join(" ")).not.toMatch(/sell [145]=/);
});

it("does not put the goods for another port forward, but keeps their button", async () => {
  hold(["metals", "metal concentrate", 1]);
  run();
  await open();
  const strip = screen.getByLabelText("sell cargo payday");
  expect(strip.querySelector("strong")).toBeNull();
  expect(text(screen.getByLabelText("what stays aboard"))).toBe("metal concentrate: for the quest");
  expect(screen.getByRole("button", { name: /^Sell 10 t metal concentrate/ })).toBeTruthy();
});

it("says at a lot that only a person buys here that the sale does not count, and sells it by its own button", async () => {
  hold(["metals", "metal concentrate", 1, {}, "person"], ["carbon_ore", "carbon ore, run-of-mine", 2, {}, "person"], ["volatiles", "water ice", 3]);
  run();
  await open();
  const note = "the buyer here is a person, and that does not count";
  expect(text(screen.getByLabelText("what stays aboard"))).toBe(`"Sell All" leaves metal concentrate: for the quest, but ${note}`);
  expect(screen.getByRole("button", { name: /^Sell 10 t metal concentrate/ })).toBeTruthy();
  cleanup();
  server.app.tacsim.openModal("inventory");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await pass(4);
  const notes = [...document.querySelectorAll(".hold-bid-hint")].filter((it) => text(it) === `For the quest: ${note}`);
  expect(notes.map((it) => /metal concentrate|carbon ore/.exec(text(it.parentElement))?.[0])).toEqual(["metal concentrate"]);
});

const asks = () => {
  const [first] = trade()["listings"] as Json[];
  const row = (id: number, minor: number, party?: string) => ({
    ...first, id, good: "metals", good_label: "metal concentrate", unit_price_minor: minor, price_text: `${minor / 100}.00cr`, ...(party ? { party } : {}),
  });
  trade()["listings"] = [row(201, 9_000, "person"), row(202, 20_000, "house"), row(203, 21_000)];
  trade()["next_after"] = null;
};
const marked = () => [...document.querySelectorAll(".lrow")].filter((row) => row.classList.contains("quest-match")).map((row) => /#(\d+)/.exec(text(row))?.[1]);

it("marks no row of a person for the quest, and still sells it", async () => {
  hold();
  asks();
  run();
  await open();
  expect(marked()).toEqual(["202", "203"]);
  const row = [...document.querySelectorAll(".lrow")].find((one) => text(one).includes("#201"))!;
  expect(text(row)).not.toContain("(Quest)");
  row.querySelector<HTMLButtonElement>(".buybtn")!.click();
  await tick();
  expect(text()).toContain("Press again to send: pays 90.00");
});

it("waits for the ship of a run, and says before the second press that a purchase into the locker does not count", async () => {
  hold();
  asks();
  Object.assign(ship(), { port: "luna_port", port_name: "Aitken Highport" });
  Object.assign(trade()["locker"] as Json, { open: true, vault_id: 77 });
  run();
  await open();
  const band = screen.getByLabelText("active quest trade guidance");
  expect(text(band)).toContain("50 t of metal concentrate, bought here once your ship is here");
  expect(marked()).toEqual([]);
  expect(screen.getByRole<HTMLButtonElement>("button", { name: "Set Quest Qty (0)" }).disabled).toBe(true);
  expect(screen.queryByRole("button", { name: /\(Quest\)/ })).toBeNull();
  document.querySelector<HTMLButtonElement>(".lrow .buybtn")!.click();
  await tick();
  expect(text()).toContain('The goods go into your locker here and do not count for "Metals Down the Corridor", which wants them bought into the hold of your ship');
  expect(server.commands).toEqual([]);
  cleanup();
  await open(QuestTrackerPanel);
  expect(text(screen.getByLabelText("What is in the way"))).toBe("50 t of metal concentrate, bought here once your ship is here");
  expect(screen.queryByRole("button", { name: /Buy Cargo/ })).toBeNull();
});

it("buys nothing where the ship is not and no locker is open, and says why", async () => {
  hold();
  asks();
  Object.assign(ship(), { port: "luna_port", port_name: "Aitken Highport" });
  trade()["locker"] = { ...(trade()["locker"] as Json), open: false, vault_id: null, items: [] };
  run();
  await open();
  const buttons = [...document.querySelectorAll<HTMLButtonElement>(".lrow .buybtn")];
  expect(buttons.map((it) => [it.disabled, it.title])).toEqual(Array(3).fill([true, "No locker"]));
  expect([...document.querySelectorAll(".lrow .short-pill")].map(text)).toEqual(Array(3).fill("No locker"));
  expect(text()).not.toContain("go into your locker here");
});

it("goes on buying while the server misses some of the load, though all of it lies aboard", async () => {
  hold(["metals", "metal concentrate", null, { qty: 60, movable_qty: 60, total_mass_kg: 60_000 }]);
  Object.assign(stowage(), { cargo_kg: 60_000 });
  asks();
  run({ have: 40, need: 60, pending: 0, stage: "buy" });
  await open();
  const band = text(screen.getByLabelText("active quest trade guidance"));
  expect(band).toContain("BUY/SELL 60 × METALS");
  expect(band).not.toMatch(/do not sell here|Sail →|before you accepted/);
  expect(text(screen.getByLabelText("quest cargo readiness"))).toBe("[QUEST] METALS: 40 / 60 u");
  expect(marked()).toEqual(["202", "203"]);
  expect(screen.getByRole<HTMLButtonElement>("button", { name: "Set Quest Qty (20)" }).disabled).toBe(false);
  cleanup();
  await open(QuestTrackerPanel);
  const tracker = text();
  expect(tracker).toContain("[HOLD] METALS: 40/60 u");
  expect(tracker).not.toMatch(/HOLD READY|READY TO LEAVE/);
});
