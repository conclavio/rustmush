// @vitest-environment jsdom
// Every card that checks a departure says the same figures, and they are the server's (doc 53 unit CL.34, 53a B-574).
import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { depart, planOf, sampledHulls, shipWith, step } from "$lib/fixtures/hulls";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS, PASSAGE_FEED } from "$lib/stores/portFeeds.svelte";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSceneDeck from "./TacsimSceneDeck.svelte";

type Row = Record<string, unknown>;

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const pass = async (): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(GATHER_MS + LATENCY_MS + 10);
  await tick();
};

/** The loaded Dray of B-574: 45 t of cargo, 42 t of fuel, and a voyage to Ceres that takes 59 t. */
function loadedDray(over: Row = {}): RecordedServer {
  const server = new RecordedServer();
  const frame = server.frames[PASSAGE_FEED]!;
  server.frames[PASSAGE_FEED] = {
    ...frame,
    passage: {
      ...(frame["passage"] as Row),
      burn_t: 59, tank_t: 42, tank_needed_t: 59, tank_short_t: 17, can_depart: false, depart_blocked_text: "The tank holds 42 t.",
      throttle_that_fits: { throttle_permille: 520, burn_t: 42, crew_days: 14, total_ic_secs: 480_000 },
      ...over,
    },
  };
  const { app } = server;
  app.tacsim.isAboardShip = true;
  app.tacsim.view3dOpen = true;
  app.tacsim.seatedAtBridgeHelm = true;
  app.tacsim.ambient = { ...app.tacsim.ambient, hullName: "Lark", docked: true, port: "Stickney Yards", settledPad: false };
  const trade: Row = {
    enabled: true, venue: "stickney", venue_label: "Stickney Yards", credits_minor: 2_500_000, credits_text: "25000.00cr",
    listings: [{ id: 42, side: "ask", good: "propellant", item: "Reaction Mass", vendor: "Yard Fuel", venue: "stickney", available_qty: 200, unit: "t", unit_price_minor: 4_000, funded: true }],
    ship: {
      hull_id: "#77", hull_name: "Lark", docked: true, port: "stickney",
      stowage: { cargo_kg: 45_000, cargo_limit_kg: 100_000, tank_kg: 42_000, tank_limit_kg: 80_000, stores_days: 146, stores_limit_days: 180, items: [] },
    },
  };
  app.tacsim.observePortTrade(trade);
  server.frames["port.trade"] = { ...server.frames["port.trade"], ...trade };
  app.quests.applyFrame({
    schema: 1, room_id: "#10", room_name: "Bridge", available: [], completed: [],
    active: [{
      key: "return_cargo", title: "Return Cargo", next_step: "Sail to Ceres Freeport",
      checkpoints: [{ id: "return_to_ceres", title: "Return to Ceres Freeport (+ship/plan ceres)", checked: false, live_ready: false }],
    }],
  });
  return server;
}

it("says 59 t on the tracker, on the helm strip and in the top-up of the sailing desk (B-574)", async () => {
  const { app } = loadedDray();
  const tracker = render(QuestTrackerPanel, { props: { app, onCmd: () => {} } });
  await pass();
  expect(tracker.container.textContent).toContain("[FUEL SHORT] Fuel 42/59 t (17 t short)");
  tracker.unmount();

  const helm = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
  await pass();
  expect(helm.container.textContent).toContain("[FUEL SHORT] Fuel 42/59 t (17 t short)");
  expect(screen.queryByRole("button", { name: /^Depart →/ })).toBeNull();
  helm.unmount();

  app.tacsim.openModal("sailing");
  app.tacsim.isAboardShip = false;
  render(TacsimPortModals, { props: { app, onCmd: () => {} } });
  await pass();
  expect(screen.getByLabelText("selected route preflight summary").textContent).toContain("Fuel 42/59 t (17 t short)");
  // 17 t at 40.00cr.
  expect(screen.getByRole("button", { name: /^Top Up.*680\.00cr/ })).toBeTruthy();
});

it("does not let her leave until the server says that she can, and gives its reason", async () => {
  for (const [over, off] of [[{}, true], [{ can_depart: true, tank_short_t: 0, depart_blocked_text: null, throttle_that_fits: null }, false]] as const) {
    const server = loadedDray(over);
    server.app.tacsim.openModal("sailing");
    render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
    await pass();
    const undock = screen.getByRole("button", { name: /Clear & Undock/ }) as HTMLButtonElement;
    expect(undock.disabled).toBe(off);
    if (off) expect(undock.title).toBe("The tank holds 42 t.");
    cleanup();
  }
});

/** The arrivals to Ceres: the soonest, two later ones and the one that fits. */
const ARRIVALS = [
  { arrive: null, fits: false, total_ic_secs: 347_044, burn_t: 59, crew_days: 10, tank_short_t: 17, stores_short_crew_days: 0 },
  { arrive: "+6h", fits: false, total_ic_secs: 518_400, burn_t: 30, crew_days: 14, tank_short_t: 0, stores_short_crew_days: 0 },
  { arrive: "+8h", fits: false, total_ic_secs: 691_200, burn_t: 20, crew_days: 18, tank_short_t: 0, stores_short_crew_days: 0 },
  { arrive: "+297m", fits: true, total_ic_secs: 427_680, burn_t: 42, crew_days: 12, tank_short_t: 0, stores_short_crew_days: 0 },
];

it("asks for the arrival that is picked, and leaves for it", async () => {
  const server = loadedDray({ arrivals: ARRIVALS, throttle_that_fits: null });
  const { app } = server;
  app.tacsim.openModal("sailing");
  const sent: string[] = [];
  render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => sent.push(cmd) } });
  await pass();
  const asked = () => server.asked.filter((ask) => ask.feed === PASSAGE_FEED).map((ask) => ask.params["arrive"]).filter(Boolean);
  const choice = () => screen.getByLabelText("arrival") as HTMLSelectElement;
  const label = () => screen.getByRole("button", { name: /^Clear & Undock/ }).textContent;
  expect([...choice().options].map((option) => option.textContent!.replace(/there .* UTC( \w+)?/, "there"))).toEqual([
    "Soonest: 59 t, 10 d, there, 17 t short", "6 h: 30 t, 14 d, there", "8 h: 20 t, 18 d, there", "On the fuel aboard: 42 t, 12 d, there", "At an hour",
  ]);
  expect(screen.getByLabelText("what a later arrival saves").textContent).toBe("About two hours more saves 29 t of fuel.");
  expect([asked(), label()]).toEqual([[], "Clear & Undock (+ship/undock ceres)"]);

  const ceres = server.frames[PASSAGE_FEED]!;
  server.frames[PASSAGE_FEED] = { ...ceres, passage: { ...(ceres["passage"] as Row), can_depart: true, depart_blocked_text: null, tank_short_t: 0 } };
  await fireEvent.change(choice(), { target: { value: "+8h" } });
  await pass();
  expect(asked()).toEqual(["+8h"]);
  expect(label()).toBe("Clear & Undock (+ship/undock ceres arrive=+8h)");
  await fireEvent.click(screen.getByRole("button", { name: /^Clear & Undock/ }));
  expect(sent).toEqual(["+ship/undock ceres arrive=+8h"]);

  await fireEvent.change(choice(), { target: { value: "fits" } });
  expect(label()).toBe("Clear & Undock (+ship/undock ceres arrive=+297m)");

  // Another port begins at the soonest arrival again.
  await fireEvent.click(screen.getByRole("button", { name: /Isidis Concession/ }));
  await pass();
  expect(choice().value).toBe("");
  expect(label()).toBe("Clear & Undock (+ship/undock isidis)");
});

it("files nothing while the arrivals of another route are unknown for the pick", async () => {
  const server = loadedDray({ arrivals: ARRIVALS });
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: shipWith(), params: { sections: ["hulls"] } };
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  const file = () => screen.getByRole("button", { name: "File Sailing Plan" }) as HTMLButtonElement;
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "+8h" } });
  await pass();
  await fireEvent.click(screen.getByRole("button", { name: "Throttle 520" }));
  expect([file().disabled, file().title]).toEqual([true, "The arrivals for this route are not known yet."]);
  await pass();
  expect([file().disabled, file().title]).toEqual([false, "+ship/order depart ceres throttle=520 arrive=+8h"]);

  // The soonest arrival needs no rows.
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "" } });
  await fireEvent.click(screen.getByRole("button", { name: /^Full Throttle/ }));
  expect(file().disabled).toBe(false);
});

it("departs for the backhaul at the arrival and the throttle of the desk", async () => {
  const server = loadedDray({ arrivals: ARRIVALS });
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: shipWith(), params: { sections: ["hulls"] } };
  const { app } = server;
  const boards = { by_good: { industrial_parts: [
    { venue: "ceres", port_name: "Ceres Freeport", best_ask_minor: 20_000, best_ask_qty: 120 },
    { venue: "stickney", port_name: "Stickney Yards", best_bid_minor: 32_000, best_bid_qty: 120 },
  ] } };
  server.frames["port.trade"] = { ...server.frames["port.trade"], market_bulletins: boards };
  app.tacsim.observePortTrade({ ...server.frames["port.trade"] });
  app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.press(cmd) } });
  await pass();
  const queue = () => screen.getByRole("button", { name: /^Queue Backhaul/ }) as HTMLButtonElement;
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "+8h" } });
  await pass();
  await fireEvent.click(screen.getByRole("button", { name: "Throttle 520" }));
  expect(queue().disabled).toBe(true);
  await pass();
  await fireEvent.click(queue());
  await tick();
  expect(server.commands.at(-1)).toMatch(/^\+ship\/order check depart ceres throttle=520 arrive=\+8h; ?buy industrial_parts/);
});

it("takes an hour in the player's own time, and sends it in UTC", async () => {
  vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(420);
  const server = loadedDray({ arrivals: ARRIVALS, throttle_that_fits: null });
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "hour" } });
  expect(document.body.textContent).toContain("Until then she sails for the soonest arrival.");
  await fireEvent.change(screen.getByLabelText("arrival, hour in your own time"), { target: { value: "07:10" } });
  expect(screen.getByLabelText("arrival, hour in your own time").nextElementSibling?.textContent).toBe("your own time");
  expect(screen.getByRole("button", { name: /^Clear & Undock/ }).textContent).toBe("Clear & Undock (+ship/undock ceres arrive=14:10)");
  vi.restoreAllMocks();
});

it("shows no choice for a passage with one time", async () => {
  const server = loadedDray();
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: shipWith(), params: { sections: ["hulls"] } };
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  expect(screen.queryByLabelText("arrival")).toBeNull();
  await fireEvent.click(screen.getByRole("button", { name: "Depart" }));
  // The leg goes to the same port from this berth, so it has one time too. To another port nobody knows.
  expect(screen.queryByLabelText("depart arrival")).toBeNull();
  await fireEvent.change(screen.getByLabelText("depart destination"), { target: { value: "isidis" } });
  expect(screen.getByLabelText("depart arrival")).toBeTruthy();
});

it("tops up at the board for the arrival that was picked, and not for the soonest", async () => {
  const server = loadedDray({ arrivals: ARRIVALS, throttle_that_fits: null });
  const { app } = server;
  app.tacsim.isAboardShip = false;
  app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app, onCmd: () => {} } });
  await pass();
  const soonest = server.frames[PASSAGE_FEED]!;
  server.named["arrive"] = { ...soonest, passage: { ...(soonest["passage"] as Row), burn_t: 45, tank_needed_t: 45, tank_short_t: 3 } };
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "+6h" } });
  await pass();
  app.tacsim.activeModal = "trade";
  await pass();
  expect(screen.getByLabelText("route supply top-up").textContent).toContain("Fuel 42/45t (+3t)");
});

it("begins at the soonest arrival again when a departure was filed", async () => {
  const server = loadedDray({ arrivals: ARRIVALS, throttle_that_fits: null });
  const fleet = (plan: Row | null): Row => ({ ...server.frames["port.fleet"], hulls: shipWith(plan), params: { sections: ["hulls"] } });
  server.frames["port.fleet"] = fleet(null);
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  await fireEvent.change(screen.getByLabelText("arrival"), { target: { value: "+8h" } });
  server.change("port.fleet/hulls");
  await pass();
  expect((screen.getByLabelText("arrival") as HTMLSelectElement).value).toBe("+8h");
  server.frames["port.fleet"] = fleet(planOf([step(1, "depart for Ceres Freeport", depart("ceres"))]));
  server.change("port.fleet/hulls");
  await pass();
  expect((screen.getByLabelText("arrival") as HTMLSelectElement).value).toBe("");
});

it("offers a later leg the same arrivals, without a figure that nobody knows", async () => {
  const server = loadedDray({ arrivals: ARRIVALS });
  server.app.tacsim.openModal("sailing");
  const sent: string[] = [];
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => sent.push(cmd) } });
  await pass();
  await fireEvent.click(screen.getByRole("button", { name: "Depart" }));
  const choice = screen.getByLabelText("depart arrival") as HTMLSelectElement;
  expect([...choice.options].map((option) => option.textContent)).toEqual(["Soonest", "There in 4 h", "There in 6 h", "There in 8 h", "There in 10 h", "At an hour"]);
  await fireEvent.change(choice, { target: { value: "+10h" } });
  await fireEvent.click(screen.getByRole("button", { name: "Queue Leg" }));
  expect(sent).toEqual(["+ship/order depart ceres arrive=+10h"]);
});

it("keeps the throttle that fits as advice for a mining site, and the way back to full", async () => {
  const server = loadedDray();
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  await fireEvent.click(screen.getByRole("button", { name: "Throttle 520" }));
  expect(screen.getByRole("button", { name: /^Clear & Undock/ }).textContent).toContain("throttle=520");
  await fireEvent.click(screen.getByRole("button", { name: /^Full Throttle/ }));
  expect(screen.getByRole("button", { name: /^Clear & Undock/ }).textContent).not.toContain("throttle");
});

it("files the departure of the desk whole on a second press, and says first what it takes", async () => {
  const server = loadedDray({ burn_t: 50, tank_t: 108, tank_short_t: 0, can_depart: true, throttle_that_fits: null, total_ic_secs: 347_044 });
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: shipWith(), params: { sections: ["hulls"] } };
  const { app } = server;
  app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.press(cmd) } });
  await pass();
  screen.getByRole("button", { name: "File Sailing Plan" }).click();
  await tick();
  expect(server.commands).toEqual(["+ship/order check depart ceres"]);
  const order = { number: 1, typed_text: "depart ceres", summary: "depart for Ceres Freeport", refused_text: null, forecast: null, what: { ...depart("ceres"), when: "now" } };
  const answer = { schema: { id: "port.plan", version: 1 }, act: "check", act_kind: "ending", filed: false, refused_text: null, refused_count: 0, rev: 3, from: { venue: "ceres" }, orders: [order] };
  server.deliver("panel", { feed: "port.plan", kind: "keyframe", data: answer });
  await pass();
  expect(server.commands).toHaveLength(1);
  const said = screen.getByLabelText("departure to file").textContent;
  expect(said).toMatch(/^Ceres Freeport: 4\.0 IC days, ~4h 01m real, there about .* UTC .*\. Takes 50 of 108 t of fuel and 10 of 146 d of provisions\. 1 t of fuel stays aboard for maneuvers\.$/);
  screen.getByRole("button", { name: "Confirm Departure" }).click();
  await tick();
  expect(server.commands).toEqual(["+ship/order check depart ceres", "+ship/order file rev=3 from=ceres depart ceres"]);
});

it("gives a departure behind another order of the run no time of arrival", async () => {
  const server = loadedDray({ burn_t: 50, tank_t: 108, total_ic_secs: 347_044 });
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: shipWith(), params: { sections: ["hulls"] } };
  const { app } = server;
  app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app, onCmd: () => {} } });
  await pass();
  app.planDraft.start("Run", ["+ship/order stop", "+ship/order depart ceres"]);
  const row = { refused_text: null, forecast: null };
  const orders = [
    { ...row, number: 1, typed_text: "stop", summary: "stop", what: { kind: "stop" } },
    { ...row, number: 2, typed_text: "depart ceres", summary: "depart for Ceres Freeport", what: { ...depart("ceres"), when: "now" } },
  ];
  const answer = { schema: { id: "port.plan", version: 1 }, act: "check", act_kind: "ending", filed: false, refused_text: null, refused_count: 0, rev: 3, from: { venue: "ceres" }, orders };
  server.deliver("panel", { feed: "port.plan", kind: "keyframe", data: answer });
  await pass();
  expect(screen.getByLabelText("departure to file").textContent).toMatch(/^At her load now: Ceres Freeport: 4\.0 IC days, ~4h 01m real\. Takes 50 of 108 t/);
});

it("asks again when the captain has come aboard, and lets them leave", async () => {
  const server = loadedDray({ tank_short_t: 0, tank_t: 80, throttle_that_fits: null, depart_blocked_text: "You undock from aboard the Lark." });
  const { app } = server;
  const enter = (id: string): void => {
    const { isAboardShip, ambient } = app.tacsim;
    server.deliver("room", { id, name: "Airlock", desc: [], contents: [], exits: [], ambient: {} });
    // Only that they stand in another room is told here.
    Object.assign(app.tacsim, { isAboardShip, ambient, view3dOpen: true, seatedAtBridgeHelm: true });
  };
  enter("#40");
  render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
  await pass();
  expect(screen.queryByRole("button", { name: /^Depart →/ })).toBeNull();

  const frame = server.frames[PASSAGE_FEED]!;
  server.frames[PASSAGE_FEED] = { ...frame, passage: { ...(frame["passage"] as Row), can_depart: true, depart_blocked_text: null } };
  enter("#41");
  await pass();
  expect((screen.getByRole("button", { name: /^Depart →/ }) as HTMLButtonElement).disabled).toBe(false);
});

it("files a later leg back to the port where she lies", async () => {
  const server = loadedDray();
  const view = sampledHulls("port_fleet_plan");
  if (view.state === "data") server.frames["port.fleet"] = { ...server.frames["port.fleet"], ...view.frame, params: { sections: ["hulls"] } };
  server.app.tacsim.openModal("sailing");
  const sent: string[] = [];
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => sent.push(cmd) } });
  await pass();
  await fireEvent.click(screen.getByRole("button", { name: "Depart" }));
  const to = screen.getByLabelText("depart destination") as HTMLSelectElement;
  expect(to.value).toBe("ceres");
  await fireEvent.change(to, { target: { value: "stickney" } });
  await fireEvent.click(screen.getByRole("button", { name: "Queue Leg" }));
  expect(sent).toEqual(["+ship/order depart stickney"]);
});
