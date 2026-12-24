// @vitest-environment jsdom

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { fireEvent, screen, within } from "@testing-library/svelte";

import { render } from "$lib/fixtures/passages";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";
import ChartScreen from "./ChartScreen.svelte";
import type { GameApp } from "$lib/game.svelte";
import { ChartStore } from "$lib/stores/chart.svelte";
import { QuestsStore } from "$lib/stores/quests.svelte";

function skyChartFixture(): unknown {
  return JSON.parse(
    readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
  );
}

/** How the autopilot to a cluster is drawn: not there at a berth and on a passage, and on in free flight. */
const noOrder = { offered: false, disabled: true, reason: "There is no such order to give now." };
const orderOn = { offered: true, disabled: false, reason: null };

describe("ChartScreen quest destination guidance", () => {
  it("stays clean without an active destination quest and highlights the target body, route, and passage row when active", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const focusComposer = vi.fn();
    const tacsim = { spaceOrder: () => noOrder, selectedDestination: "ceres" };
    const app = { chart, quests, tacsim, focusComposer } as unknown as GameApp;

    const { container } = render(ChartScreen, { props: { app } });
    expect(container.querySelector(".quest-dest-banner")).toBeNull();
    expect(container.querySelector("[data-quest-body]")).toBeNull();

    // Activate Step 3 quest heading to Stickney Yards (+ship/plan stickney)
    quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Ceres Berth",
      available: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_deliver_metals",
          title: "Deliver Metals to Stickney",
          category: "guided",
          next_step: "Plot passage to Stickney Yards (+ship/plan stickney)",
          checkpoints: [
            {
              id: "sail_stickney",
              title: "Deliver 5 metals to Stickney Yards",
              instructions: "Run +ship/plan stickney and +ship/order depart stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      completed: [],
    });

    const banner = await screen.findByRole("status", { name: "active quest destination" });
    expect(banner.textContent).toContain("[QUEST]");
    expect(banner.textContent).toContain("Stickney Yards");
    expect(banner.textContent).toContain("Deliver Metals to Stickney");

    // Primary planet (Mars) gets a golden SVG objective reticle, and Stickney route + passage row highlight
    expect(container.querySelector('[data-quest-body="mars"]')).not.toBeNull();
    expect(container.querySelector("[data-quest-route]")).not.toBeNull();
    expect(container.querySelector("li.quest-row")?.textContent).toContain("[QUEST]");

    // 1-click Plan button selects stickney in TacsimStore and prefills `+ship/plan stickney`
    const planBtn = screen.getByRole("button", { name: "Plan +ship/plan stickney" });
    await fireEvent.click(planBtn);
    expect(tacsim.selectedDestination).toBe("stickney");
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
  });

  it("highlights between-steps Next Guided Offer port when off-station and shows Ground Chart jump for Step 6", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const focusComposer = vi.fn();
    const switchScreen = vi.fn().mockReturnValue(true);
    const quarry = { mode: "site", family: "volatiles" };
    const tacsim = { spaceOrder: () => noOrder, selectedDestination: "ceres" };
    const app = {
      chart,
      quests,
      tacsim,
      quarry,
      switchScreen,
      focusComposer,
    } as unknown as GameApp;

    // Between steps 3 & 4 while reading sky chart from Ceres -> highlights Stickney Yards for Jonas
    quests.applyFrame({
      schema: 1,
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "S1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "S2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "S3" },
      ],
      active: [],
      available: [],
    });

    const first = render(ChartScreen, { props: { app } });
    const banner = await screen.findByRole("status", { name: "active quest destination" });
    expect(banner.textContent).toContain("Stickney Yards");
    expect(banner.textContent).toContain("Next Guided (4/7)");
    await fireEvent.click(screen.getByRole("button", { name: "Plan +ship/plan stickney" }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
    first.unmount();

    // Active Step 6 surface mining -> offers 1-click Ground Chart (CARBON) jump
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          introduction: "Choose an open Ceres landing site such as Freeport Commons.",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    render(ChartScreen, { props: { app } });
    const groundBtn = screen.getByRole("button", { name: /Ground Chart \(CARBON\)/i });
    await fireEvent.click(groundBtn);
    expect(quarry.mode).toBe("ground");
    expect(quarry.family).toBe("carbon");
    expect(switchScreen).toHaveBeenCalledWith("quarry");
  });

  it("B-338: a pick means the port itself, and ends with the trip", async () => {
    const at = (port: string, body: string) => {
      const raw = skyChartFixture() as {
        chart: { vantage: { port: string; body: string }; routes: Array<{ to: string; venue: string; body: string }> };
      };
      // From Stickney the server lists Ceres Freeport too, after the first site on Ceres.
      if (body !== "ceres") raw.chart.routes.push({ ...raw.chart.routes[0]!, to: "Ceres Freeport", venue: "ceres" });
      Object.assign(raw.chart.vantage, { port, body });
      return raw;
    };
    const chart = new ChartStore();
    chart.applyKeyframe(at("Stickney Yards", "phobos"));
    const submit = vi.fn();
    const app = {
      chart,
      quests: new QuestsStore(),
      tacsim: {
        spaceOrder: () => noOrder, selectedDestination: "stickney" },
      focusComposer: vi.fn(),
      submit,
    } as unknown as GameApp;
    const { container, rerender } = render(ChartScreen, { props: { app } });
    const sail = (voyage: object | null) =>
      rerender({ app: { ...app, tacsim: { ...app.tacsim, trade: { voyage } } } as unknown as GameApp });
    const depart = () => container.querySelector<HTMLButtonElement>(".drawer-btn.depart")!;
    const press = async (body: string) => {
      await fireEvent.click(container.querySelector(`[data-map-body="${body}"]`)!);
      await fireEvent.click(depart());
    };

    // Both Ahuna Flank and Ceres Freeport are on Ceres, and Ahuna Flank is listed first.
    await press("ceres");
    expect(submit.mock.calls).toEqual([["+ship/undock ceres"]]);

    // The ship arrives, and the player asks for a new chart.
    await sail({ destination: "ceres" });
    expect(depart().textContent?.trim()).toBe("Under Way");
    await sail(null);
    chart.applyKeyframe(at("Ceres Freeport", "ceres"));
    await tick();
    expect(depart().textContent?.trim()).toBe("Pick a Route First");
    // The body that the ship is at names no one port.
    await press("ceres");
    expect(depart().disabled).toBe(true);
    expect(submit).toHaveBeenCalledTimes(1);
    await press("vesta");
    expect(submit).toHaveBeenLastCalledWith("+ship/undock rheasilvia");
    // The chart of a player who boards can name another port, but the ship did not move.
    chart.applyKeyframe(at("Stickney Yards", "phobos"));
    await tick();
    expect(depart().textContent?.trim()).toBe("Undock & Depart");
    // After the trip a chart that names the same port as before does not bring the pick back.
    await sail({ destination: "rheasilvia" });
    await sail(null);
    chart.applyKeyframe(at("Stickney Yards", "phobos"));
    await tick();
    expect(depart().textContent?.trim()).toBe("Pick a Route First");
  });

  it("sorts the quest destination passage row first and prefills +ship/plan when clicked", async () => {
    const raw = skyChartFixture() as {
      chart: { routes: Array<{ to: string; venue: string; body: string }> };
    };
    // Ensure a non-stickney route precedes stickney in raw server order
    const stickneyIdx = raw.chart.routes.findIndex(
      (r) => r.venue.toLowerCase() === "stickney" || r.to.toLowerCase().includes("stickney"),
    );
    if (stickneyIdx === 0 && raw.chart.routes.length > 1) {
      const [first] = raw.chart.routes.splice(0, 1);
      raw.chart.routes.push(first!);
    }

    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney",
              instructions: "+ship/plan stickney",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const tacsim = { spaceOrder: () => noOrder, selectedDestination: "ceres" };
    const app = { chart, quests, tacsim, focusComposer } as unknown as GameApp;

    const { container } = render(ChartScreen, { props: { app } });
    const rows = [...container.querySelectorAll("ul.passage-list li")];
    expect(rows.length).toBeGreaterThanOrEqual(1);
    expect(rows[0]!.classList.contains("quest-row")).toBe(true);
    expect(rows[0]!.textContent).toContain("[QUEST]");

    const btn = rows[0]!.querySelector("button.passage-btn") as HTMLButtonElement;
    await fireEvent.click(btn);
    expect(tacsim.selectedDestination).toBe("stickney");
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");
  });

  it("displays Step 6/7 badge, highlights Ceres during surface mining, and transitions to Ceres return post-mine", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const focusComposer = vi.fn();
    const tacsim = { spaceOrder: () => noOrder, selectedDestination: "stickney" };
    const app = { chart, quests, tacsim, focusComposer } as unknown as GameApp;

    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const { container } = render(ChartScreen, { props: { app } });
    const banner = await screen.findByRole("status", { name: "active quest destination" });
    expect(banner.textContent).toContain("Step 6/7");
    expect(container.querySelector('[data-quest-body="ceres"]')).not.toBeNull();

    // Once mining completes -> flips to Return Destination: Ceres Freeport (+ship/plan ceres)
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });
    const planBtn = await screen.findByRole("button", { name: "Plan +ship/plan ceres" });
    await fireEvent.click(planBtn);
    expect(tacsim.selectedDestination).toBe("ceres");
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ceres");
  });

  it("shows live pre-flight Fuel/Stores readiness before departure and flips to [QUEST ARRIVED] once at destination port", async () => {
    const raw = skyChartFixture() as { chart: { vantage: { port: string; body: string } } };
    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "+ship/plan stickney and sell metals.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const app1 = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        selectedDestination: "ceres",
        isAboardShip: true,
        ambient: {
          ownStowage: {
            cargoKg: 5000,
            propellantKg: 0,
            provisionsCrewDays: 0,
            cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
          },
        },
      },
      focusComposer,
    } as unknown as GameApp;

    // 1. At Ceres heading to Stickney with 0 fuel/stores -> what is short
    const r1 = render(ChartScreen, { props: { app: app1 } });
    const pf = await screen.findByLabelText("chart sailing preflight");
    expect(pf.textContent).toContain("[FUEL AND PROVISIONS SHORT]");
    expect(pf.textContent).toContain("Fuel 0/50 t (50 t short)");
    r1.unmount();

    // 2. Vantage now at Stickney Yards aboard ship -> [QUEST ARRIVED] + Step Ashore (+ship/leave)
    raw.chart.vantage.port = "Stickney Yards";
    raw.chart.vantage.body = "stickney";
    chart.applyKeyframe(raw);
    render(ChartScreen, { props: { app: app1 } });
    const banner = await screen.findByRole("status", { name: "active quest destination" });
    expect(banner.textContent).toContain("[QUEST ARRIVED] Step 3/7");
    expect(banner.textContent).toContain("At Stickney Yards");
    expect(screen.queryByLabelText("chart sailing preflight")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: /Step Ashore \(\+ship\/leave\)/i }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
  });

  it("shows cargo-aware pre-flight and guards Step 6 post-mine ChartScreen with [RECOVER RIG FIRST] until ore is stowed", async () => {
    const raw = skyChartFixture() as { chart: { vantage: { port: string; body: string } } };
    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    const focusComposer = vi.fn();

    // 1. Step 3 with fuel & stores OK but 0/5 metals -> [CHECK BEFORE UNDOCK] with ✗ metals 0/5
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Buy 5t metals (+market/buy metals 5) then +ship/plan stickney and sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const ownStowage = {
      cargoKg: 0,
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [] as Array<{ good: string; label: string; qty: number }>,
    };
    const app = {
      chart,
      quests,
      needs: {},
      tacsim: {
        spaceOrder: () => noOrder,
        selectedDestination: "ceres",
        ambient: { ownStowage, settledPad: false },
      },
      focusComposer,
    } as unknown as GameApp;

    const r1 = render(ChartScreen, { props: { app } });
    const pfMissing = await screen.findByLabelText("chart sailing preflight");
    expect(pfMissing.textContent).toContain("[CARGO MISSING]");
    expect(pfMissing.textContent).toContain("✗ metals 0/5");
    r1.unmount();

    ownStowage.cargoKg = 5000;
    ownStowage.cargoLines = [{ good: "tacsim:metals", label: "Metals", qty: 5 }];
    const r2 = render(ChartScreen, { props: { app } });
    const pfOk = await screen.findByLabelText("chart sailing preflight");
    expect(pfOk.textContent).toContain("[READY TO LEAVE]");
    expect(pfOk.classList.contains("ok")).toBe(false);
    expect(pfOk.textContent).toContain("✓ metals 5/5");
    r2.unmount();

    // 2. Step 6 post-mine with 0t ore stowed (even with Ceres vantage & settledPad) -> [RECOVER RIG FIRST] (+tv/1 recover go)
    ownStowage.cargoKg = 0;
    ownStowage.cargoLines = [];
    (app.tacsim.ambient as { settledPad: boolean }).settledPad = true;
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
          ],
        },
      ],
    });
    const r3 = render(ChartScreen, { props: { app } });
    const bRecover = await screen.findByRole("status", { name: "active quest destination" });
    expect(bRecover.textContent).toContain("[RECOVER RIG FIRST] Step 6/7");
    expect(bRecover.classList.contains("recover")).toBe(true);
    expect(bRecover.classList.contains("arrived")).toBe(false);
    expect(screen.queryByRole("button", { name: "Plan +ship/plan ceres" })).toBeNull();
    const recBtn = screen.getByRole("button", { name: /Recover Rig \(\+tv\/1 recover go\)/i });
    expect(recBtn.classList.contains("recover")).toBe(true);
    await fireEvent.click(recBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    r3.unmount();

    // 3. Rig recovered (1t carbon_ore stowed) -> emerald .arrived [ORE HOLD READY] Return to: Ceres Freeport + Plan +ship/plan ceres
    focusComposer.mockClear();
    ownStowage.cargoKg = 1000;
    ownStowage.cargoLines = [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }];
    render(ChartScreen, { props: { app } });
    const bReady = await screen.findByRole("status", { name: "active quest destination" });
    expect(bReady.textContent).toContain("[ORE HOLD READY] Step 6/7");
    expect(bReady.classList.contains("arrived")).toBe(true);
    expect(bReady.classList.contains("recover")).toBe(false);
    expect(bReady.textContent).toContain("Return to: Ceres Freeport");
    await fireEvent.click(screen.getByRole("button", { name: "Plan +ship/plan ceres" }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ceres");
  });

  it("offers actionable Restock Provisions / Step Ashore prefill buttons on Sky Chart when pre-flight is blocked", async () => {
    const raw = skyChartFixture();
    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Stock provisions and propellant, check +ship/plan stickney, and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const ownStowage = {
      cargoKg: 1000,
      propellantKg: 12_000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };
    const app = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        isAboardShip: false,
        ambient: { port: "ceres", settledPad: false, ownStowage },
        trade: { hullId: "#99", hullPort: "ceres", stowage: ownStowage },
      },
      focusComposer,
    } as unknown as GameApp;

    // 1. Ashore at Ceres with 0d stores -> Restock Provisions (Co-op Chandlery) prefills +market/list
    const r1 = render(ChartScreen, { props: { app } });
    const restockBtn = await screen.findByRole("button", {
      name: "Restock Provisions (Co-op Chandlery)",
    });
    await fireEvent.click(restockBtn);
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    r1.unmount();

    // 2. Aboard ship docked at Ceres with 0d stores -> Step Ashore to Restock (+ship/leave)
    focusComposer.mockClear();
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    render(ChartScreen, { props: { app } });
    const leaveBtn = await screen.findByRole("button", {
      name: "Step Ashore to Restock (+ship/leave)",
    });
    await fireEvent.click(leaveBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
  });

  it("shows Step 6 pre-expedition preflight warning and Restock / Step Ashore buttons on Sky Chart", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const dryStowage = {
      cargoKg: 0,
      propellantKg: 12_000,
      provisionsCrewDays: 0,
      cargoLines: [],
    };
    const app = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        isAboardShip: false,
        ambient: { port: "ceres", settledPad: false, ownStowage: dryStowage },
        trade: { hullId: "#99", hullPort: "ceres", stowage: dryStowage },
      },
      focusComposer,
    } as unknown as GameApp;

    const r1 = render(ChartScreen, { props: { app } });
    const pf = await screen.findByLabelText("chart sailing preflight");
    expect(pf.textContent).toContain("[PROVISIONS SHORT]");
    const restockBtn = await screen.findByRole("button", {
      name: "Restock Provisions (Co-op Chandlery)",
    });
    await fireEvent.click(restockBtn);
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    r1.unmount();

    focusComposer.mockClear();
    (app.tacsim as unknown as { isAboardShip: boolean }).isAboardShip = true;
    render(ChartScreen, { props: { app } });
    const leaveBtn = await screen.findByRole("button", {
      name: "Step Ashore to Restock (+ship/leave)",
    });
    await fireEvent.click(leaveBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
  });

  it("shows Recover Rig & Ground Chart buttons instead of Buy carbon ore on Sky Chart when Step 7 has 0t carbon_ore stowed", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Check +ship/plan stickney and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const emptyHold = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 10, cargoLines: [] };
    const app = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        isAboardShip: false,
        ambient: { port: "ceres", settledPad: false, ownStowage: emptyHold },
        trade: { hullId: "#99", hullPort: "ceres", stowage: emptyHold },
      },
      focusComposer,
    } as unknown as GameApp;

    render(ChartScreen, { props: { app } });
    expect(screen.queryByRole("button", { name: /Buy carbon ore/i })).toBeNull();
    await fireEvent.click(await screen.findByRole("button", { name: "Recover Rig (+tv/1 recover go)" }));
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    await fireEvent.click(await screen.findByRole("button", { name: "Ground Chart (+chart/ground)" }));
    expect(focusComposer).toHaveBeenCalledWith("+chart/ground");
  });

  it("shows surface pad no-market note instead of Restock/Step Ashore buttons on Sky Chart during Step 6 return with 0d stores", () => {
    const chart = new ChartStore();
    const baseChart = skyChartFixture() as Record<string, unknown>;
    chart.applyKeyframe({
      ...baseChart,
      vantage: { body: "ceres", port: "Freeport Commons" },
    });
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore at a Ceres landing site",
              instructions: "Run +tv/1 mine go and return to Ceres Freeport.",
              room_entry: "room.c07_exchange",
              checked: true,
              live_ready: true,
            },
          ],
        },
      ],
    });
    const holdWithOre = {
      cargoKg: 1_000,
      propellantKg: 12_000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };
    const app = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        isAboardShip: true,
        ambient: { port: "commons", docked: false, settledPad: true, ownStowage: holdWithOre },
        trade: { hullId: "#99", hullPort: "commons", stowage: holdWithOre },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(ChartScreen, { props: { app } });
    const note = screen.getByLabelText("surface pad no market note");
    expect(note.textContent).toContain("Surface pad (no market) — restock at Ceres Freeport");
    expect(screen.queryByRole("button", { name: /Step Ashore to Restock/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /Restock Provisions/i })).toBeNull();
  });

  it("Wave 177: displays real wall-clock transit ETA, live supply readiness, and destination cargo payout on passage rows", () => {
    const raw = skyChartFixture() as {
      chart: {
        routes: Array<{
          to: string;
          venue: string;
          body: string;
          loaded?: { total_s: number; burn_t: number; crew_days: number };
        }>;
      };
    };
    const stickney = raw.chart.routes.find(
      (r) => r.venue.toLowerCase() === "stickney" || r.body.toLowerCase() === "phobos",
    );
    if (stickney?.loaded) {
      stickney.loaded.total_s = 356_451;
      stickney.loaded.burn_t = 50;
      stickney.loaded.crew_days = 5;
    }

    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();

    // 1. Low fuel (20/50t) + low stores (2/5d) + 30t Metals + 10t Water Ice -> warns shortfall AND shows Cargo ~10400cr
    const lowStowage = {
      cargoKg: 40_000,
      cargoMaxKg: 100_000,
      cargoL: 48_000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 2,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "metal concentrate", qty: 30, unit: "t", massKg: 30_000 },
        { good: "volatiles", label: "water ice", qty: 10, unit: "t", massKg: 10_000 },
      ],
    };
    const appLow = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        selectedDestination: "stickney",
        ambient: { port: "ceres", docked: true, settledPad: false, ownStowage: lowStowage },
        trade: { hullId: "#97", hullPort: "ceres", stowage: lowStowage },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const r1 = render(ChartScreen, { props: { app: appLow } });
    const stickneyBtn1 = screen.getByRole("button", { name: /stickney/i });
    expect(stickneyBtn1.textContent).toContain("~4h 08m real");
    // The row has the chart's figure, and says whose it is. The verdict is in the drawer (53a B-574).
    expect(stickneyBtn1.textContent).toContain("empty hull 50 t");
    expect(stickneyBtn1.textContent).not.toMatch(/short|READY/);
    expect(stickneyBtn1.textContent).toContain("Cargo ~10400cr");
    r1.unmount();

    // 2. Fueled (55/50t) & provisioned (10/5d) -> the row is the same
    const readyStowage = { ...lowStowage, propellantKg: 55_000, provisionsCrewDays: 10 };
    const appReady = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        selectedDestination: "stickney",
        ambient: { port: "ceres", docked: true, settledPad: false, ownStowage: readyStowage },
        trade: { hullId: "#97", hullPort: "ceres", stowage: readyStowage },
      },
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    render(ChartScreen, { props: { app: appReady } });
    const stickneyBtn2 = screen.getByRole("button", { name: /stickney/i });
    expect(stickneyBtn2.textContent).toContain("~4h 08m real");
    expect(stickneyBtn2.textContent).toContain("empty hull 50 t");
    expect(stickneyBtn2.querySelector(".ok")).toBeNull();
    expect(stickneyBtn2.textContent).toContain("Cargo ~10400cr");
  });

  it("Wave C: renders Map Route & Preflight Drawer with clickable SVG body, bulletin payout, and 1-click inline turnaround", async () => {
    const raw = skyChartFixture() as {
      chart: {
        routes: Array<{
          to: string;
          venue: string;
          body: string;
          loaded?: { total_s: number; burn_t: number; crew_days: number };
        }>;
      };
    };
    const stickney = raw.chart.routes.find(
      (r) => r.venue.toLowerCase() === "stickney" || r.body.toLowerCase() === "phobos",
    );
    if (stickney?.loaded) {
      stickney.loaded.total_s = 356_451;
      stickney.loaded.burn_t = 50;
      stickney.loaded.crew_days = 5;
    }

    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    const submit = vi.fn();
    const focusComposer = vi.fn();

    const lowStowage = {
      cargoKg: 10_000,
      cargoMaxKg: 100_000,
      cargoL: 4_000,
      cargoMaxL: 120_000,
      propellantKg: 20_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 2,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "metals", label: "Metal Concentrate", qty: 10, unit: "t", massKg: 10_000 }],
    };

    const app = {
      chart,
      quests,
      tacsim: {
        spaceOrder: () => noOrder,
        selectedDestination: "ceres",
        goodsById: new Map(),
        ambient: { port: "ceres", docked: true, settledPad: false, ownStowage: lowStowage },
        trade: {
          hullId: "#97",
          hullPort: "ceres",
          creditsMinor: 500_000,
          stowage: lowStowage,
          asks: [
            {
              listingId: 501,
              side: "ask",
              goodId: "propellant",
              itemName: "Reaction Mass",
              vendorName: "Occator",
              venue: "ceres",
              quantity: 100,
              unit: "t",
              unitPriceMinor: 1200,
              unitPriceText: "12.00cr",
              funded: true,
            },
            {
              listingId: 502,
              side: "ask",
              goodId: "provisions",
              itemName: "Voyage Provisions",
              vendorName: "Co-op",
              venue: "ceres",
              quantity: 100,
              unit: "d",
              unitPriceMinor: 1500,
              unitPriceText: "15.00cr",
              funded: true,
            },
          ],
          marketBulletins: {
            publishedIcDay: 21,
            publishedIcSecs: 0,
            ageIcHours: 2,
            cadence: "daily",
            byGood: {
              metals: [
                {
                  venue: "stickney",
                  portId: "stickney",
                  portName: "Stickney Yards",
                  bestBidMinor: 31000,
                  bestBidText: "310.00cr",
                  bidQty: 50,
                  bestAskMinor: null,
                  bestAskText: null,
                  askQty: 0,
                  isCurrentPort: false,
                },
              ],
            },
          },
        },
      },
      submit,
      focusComposer,
    } as unknown as GameApp;

    const { container } = render(ChartScreen, { props: { app } });

    // B-338: nobody picked a route yet, so the drawer shows one and sends no ship there.
    const depart = () => container.querySelector<HTMLButtonElement>(".drawer-btn.depart")!;
    expect(depart().disabled).toBe(true);
    expect(depart().textContent?.trim()).toBe("Pick a Route First");

    // Click Mars on the SVG map -> focuses Stickney route in the Preflight Drawer
    const marsHit = container.querySelector('[data-map-body="mars"]') as SVGElement | null;
    expect(marsHit).not.toBeNull();
    await fireEvent.click(marsHit!);
    expect(depart().textContent?.trim()).toBe("Undock & Depart");
    // She is short of fuel, so the server would refuse her (B-338).
    expect(depart().disabled).toBe(true);
    expect(depart().title).toBe("The tank is short.");

    const drawer = screen.getByLabelText("map route preflight drawer");
    expect(drawer.textContent).toContain("Route Preflight: Stickney Yards");
    expect(drawer.textContent).toContain("Fuel 20/50 t (30 t short)");
    expect(drawer.textContent).toContain("Provisions 2/5 d (3 d short)");
    // Uses live daily bulletin bid (310cr/t * 10t = 3100cr)
    expect(drawer.textContent).toContain("Est. Cargo ~3100cr");

    // The inline turnaround buys the exact route deficit from the map, on the second press
    const requestPortTrade = vi.fn();
    Object.assign(app.tacsim, { requestPortTrade });
    await fireEvent.click(screen.getByRole("button", { name: /^Top Up Fuel \(\+30t/ }));
    expect(submit).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Top Up Fuel (+30t · 360.00cr)" }));
    expect(submit).toHaveBeenCalledWith("+market/buy #501=30 go max=36000");
    expect(requestPortTrade).toHaveBeenCalledTimes(1);

    await fireEvent.click(screen.getByRole("button", { name: /^Top Up Stores \(\+3d/ }));
    expect(submit).toHaveBeenCalledTimes(1);
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Top Up Stores (+3d · 45.00cr)" }));
    expect(submit).toHaveBeenCalledWith("+market/buy #502=3 go max=4500");

    // Plot Route & Undock & Depart actions work cleanly
    await fireEvent.click(screen.getByRole("button", { name: "Plot Route" }));
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan stickney");

    await fireEvent.click(screen.getByRole("button", { name: "Undock & Depart" }));
    expect(submit).not.toHaveBeenCalledWith("+ship/undock stickney");
  });

  it("Wave JW: Route Preflight Drawer disables Undock & Depart when ship is wrecked, docking, or under way", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const submit = vi.fn();
    const focusComposer = vi.fn();

    const makeChartApp = (opts: { hullPct?: number | null; docking?: boolean; underway?: boolean }) =>
      ({
        chart,
        quests,
        picture: { spaceDockingData: opts.docking ? { active: true } : null },
        tacsim: {
        spaceOrder: () => noOrder,
          selectedDestination: "stickney",
          goodsById: new Map(),
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false },
          trade: {
            hullId: "#97",
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
            asks: [],
          },
        },
        submit,
        focusComposer,
      }) as unknown as GameApp;

    const r1 = render(ChartScreen, { props: { app: makeChartApp({ hullPct: 0 }) } });
    const wreckBtn = screen.getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement;
    expect(wreckBtn.disabled).toBe(true);
    r1.unmount();

    const r2 = render(ChartScreen, { props: { app: makeChartApp({ docking: true }) } });
    const dockBtn = screen.getByRole("button", { name: "Docking Active" }) as HTMLButtonElement;
    expect(dockBtn.disabled).toBe(true);
    r2.unmount();

    const r3 = render(ChartScreen, { props: { app: makeChartApp({ underway: true }) } });
    const wayBtn = screen.getByRole("button", { name: "Under Way" }) as HTMLButtonElement;
    expect(wayBtn.disabled).toBe(true);
    // Review B-200: Cluster Autopilot buttons must also disable while on an active port voyage.
    const bestClusterAp = screen.getByRole("button", { name: /Autopilot Best/i }) as HTMLButtonElement;
    expect(bestClusterAp.disabled).toBe(true);
    const kirkwoodAp = screen.getByRole("button", { name: /Autopilot to Kirkwood/i }) as HTMLButtonElement;
    expect(kirkwoodAp.disabled).toBe(true);
    r3.unmount();
  });

  it("Wave KM: Sky Chart hides inline turnaround fixes and Step Ashore CTAs when ship is wrecked, docking, or under way", () => {
    const raw = skyChartFixture() as {
      chart: {
        routes: Array<{
          to: string;
          venue: string;
          body: string;
          loaded?: { total_s: number; burn_t: number; crew_days: number };
        }>;
      };
    };
    const stickney = raw.chart.routes.find(
      (r) => r.venue.toLowerCase() === "stickney" || r.body.toLowerCase() === "phobos",
    );
    if (stickney?.loaded) {
      stickney.loaded.burn_t = 50;
      stickney.loaded.crew_days = 5;
    }
    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();
    const lowStowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 1,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };

    const makeApp = (opts: { hullPct?: number; docking?: boolean; underway?: boolean }) =>
      ({
        chart,
        quests,
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        tacsim: {
        spaceOrder: () => noOrder,
          isAboardShip: true,
          selectedDestination: "stickney",
          goodsById: new Map(),
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false, ownStowage: lowStowage },
          trade: {
            hullId: "#97",
            hullPort: "ceres",
            creditsMinor: 500_000,
            stowage: lowStowage,
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
            asks: [
              {
                listingId: 801,
                side: "ask",
                goodId: "propellant",
                itemName: "Reaction Mass",
                vendorName: "Occator",
                venue: "ceres",
                quantity: 100,
                unit: "t",
                unitPriceMinor: 1200,
                unitPriceText: "12.00cr",
                funded: true,
              },
            ],
          },
        },
        submit: vi.fn(),
        focusComposer: vi.fn(),
      }) as unknown as GameApp;

    // Healthy docked baseline shows inline turnaround fix
    const r0 = render(ChartScreen, { props: { app: makeApp({}) } });
    expect(screen.queryByLabelText("inline route turnaround")).not.toBeNull();
    r0.unmount();

    // Wrecked, docking, and under way all hide inline turnaround fix
    for (const opts of [{ hullPct: 0 }, { docking: true }, { underway: true }]) {
      const r = render(ChartScreen, { props: { app: makeApp(opts) } });
      expect(screen.queryByLabelText("inline route turnaround")).toBeNull();
      r.unmount();
    }
  });

  it("Wave KX: guards ChartScreen Plan/Plot/passage routes when wrecked or docking, suppresses aboard market/arrived fallthrough when blocked", async () => {
    const rawCeres = skyChartFixture() as Record<string, unknown>;
    const chartCeres = new ChartStore();
    chartCeres.applyKeyframe(rawCeres);

    const chartStickney = new ChartStore();
    chartStickney.applyKeyframe({
      ...rawCeres,
      chart: {
        ...(rawCeres.chart as Record<string, unknown>),
        vantage: { body: "phobos", port: "Stickney Yards" },
      },
    });

    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_first_cargo_run",
          title: "First Cargo Run",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "deliver_ice",
              title: "Deliver Water Ice to Stickney Yards",
              instructions: "Run +ship/plan stickney.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const dryStowage = {
      cargoKg: 0,
      propellantKg: 2_000,
      provisionsCrewDays: 0,
      cargoLines: [],
    };

    const makeApp = (opts: {
      chartStore?: ChartStore;
      hullPct?: number;
      docking?: boolean;
      underway?: boolean;
    }) => {
      const focusComposer = vi.fn();
      const app = {
        chart: opts.chartStore ?? chartCeres,
        quests,
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        tacsim: {
        spaceOrder: () => noOrder,
          isAboardShip: true,
          selectedDestination: "stickney",
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false, ownStowage: dryStowage },
          trade: {
            hullId: "#99",
            hullPort: "ceres",
            stowage: dryStowage,
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
          },
        },
        focusComposer,
      } as unknown as GameApp;
      return { app, focusComposer };
    };

    // 1. Wrecked hull disables Plan +ship/plan, Plot Route, and passage rows, and does NOT fall through to station +market/list restock buttons
    const w = makeApp({ hullPct: 0 });
    const rW = render(ChartScreen, { props: { app: w.app } });
    const planBtnW = screen.getByRole("button", { name: "Plan +ship/plan stickney" }) as HTMLButtonElement;
    const plotBtnW = screen.getByRole("button", { name: "Plot Route" }) as HTMLButtonElement;
    expect(planBtnW.disabled).toBe(true);
    expect(plotBtnW.disabled).toBe(true);
    expect(screen.queryByRole("button", { name: /Step Ashore to Restock/i })).toBeNull();
    expect(screen.queryByRole("button", { name: /\+market\/list/i })).toBeNull();
    expect(screen.getByLabelText("chart aboard restock blocked").textContent).toContain("Hull wrecked");
    for (const pBtn of document.querySelectorAll("button.passage-btn")) {
      expect((pBtn as HTMLButtonElement).disabled).toBe(true);
    }
    await fireEvent.click(planBtnW);
    await fireEvent.click(plotBtnW);
    expect(w.focusComposer).not.toHaveBeenCalled();
    rW.unmount();

    // 2. Active 6-DOF docking disables Plot Route and suppresses [QUEST ARRIVED] at Stickney vantage
    const d = makeApp({ chartStore: chartStickney, docking: true });
    const rD = render(ChartScreen, { props: { app: d.app } });
    expect((screen.getByRole("button", { name: "Plot Route" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByLabelText("active quest destination").textContent).not.toContain("[QUEST ARRIVED]");
    expect(screen.queryByRole("button", { name: /Step Ashore/i })).toBeNull();
    rD.unmount();
  });

  it("Wave LZ: shows held-cargo net P/L, [BEST SELL] route badge, and outbound bulletin arbitrage load CTA with underway/wrecked guards", async () => {
    const raw = skyChartFixture() as Record<string, unknown>;
    const chart = new ChartStore();
    chart.applyKeyframe(raw);
    const quests = new QuestsStore();

    const loadedStowage = {
      cargoKg: 15_000,
      cargoMaxKg: 100_000,
      cargoL: 8_000,
      cargoMaxL: 120_000,
      propellantKg: 60_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 20,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        {
          good: "metals",
          label: "Metal Concentrate",
          qty: 10,
          unit: "t",
          avgCostMinor: 20_000,
          totalCostMinor: 200_000,
          costSource: "purchased",
        },
        {
          good: "carbon_ore",
          label: "Carbon Ore",
          qty: 5,
          unit: "t",
          avgCostMinor: 0,
          totalCostMinor: 0,
          costSource: "mined",
        },
      ],
    };

    const bulletins = {
      publishedIcDay: 25,
      publishedIcSecs: 2_160_000,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 30_000,
            bestBidText: "300.00cr",
            bidQty: 200,
            bestAskMinor: null,
            bestAskText: "",
            askQty: 0,
            isCurrentPort: false,
          },
          {
            venue: "luna",
            portId: "luna",
            portName: "Aitken Basin",
            bestBidMinor: 23_000,
            bestBidText: "230.00cr",
            bidQty: 100,
            bestAskMinor: null,
            bestAskText: "",
            askQty: 0,
            isCurrentPort: false,
          },
        ],
        carbon_ore: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 8_000,
            bestBidText: "80.00cr",
            bidQty: 200,
            bestAskMinor: null,
            bestAskText: "",
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };

    const makeApp = (opts: { hullPct?: number; underway?: boolean; emptyHold?: boolean } = {}) => {
      const submit = vi.fn();
      const stowage = opts.emptyHold
        ? { ...loadedStowage, cargoKg: 0, cargoL: 0, cargoLines: [] }
        : loadedStowage;
      const app = {
        chart,
        quests,
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
        spaceOrder: () => noOrder,
          isAboardShip: false,
          selectedDestination: "stickney",
          goodsById: new Map(),
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          ambient: { port: "ceres", docked: !opts.underway, settledPad: false, ownStowage: stowage },
          trade: {
            hullId: "#701",
            hullPort: "ceres",
            creditsMinor: 100_000,
            stowage,
            marketBulletins: bulletins,
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
            asks: [
              {
                listingId: 701,
                side: "ask",
                goodId: "metals",
                itemName: "Metal Concentrate",
                vendorName: "Occator Foundry",
                venue: "ceres",
                quantity: 20,
                unit: "t",
                unitPriceMinor: 20_000,
                unitPriceText: "200.00cr",
                funded: true,
              },
            ],
          },
        },
        submit,
        focusComposer: vi.fn(),
      } as unknown as GameApp;
      return { app, submit };
    };

    // 1. Docked with loaded cargo: drawer + Stickney passage show [BEST SELL], ~3400cr (+1400cr net), and 1-click Load 5t Metal Concentrate
    const ok = makeApp();
    const r1 = render(ChartScreen, { props: { app: ok.app } });
    const drawer = screen.getByLabelText("map route preflight drawer");
    expect(drawer.textContent).toContain("[BEST SELL]");
    expect(drawer.textContent).toContain("Est. Cargo ~3400cr (+1400cr net)");
    const arbBar = screen.getByLabelText("outbound trade arbitrage");
    expect(arbBar.textContent).toContain("Metal Concentrate");
    expect(arbBar.textContent).toContain("+100cr/t, est. +500cr for 5t");
    const loadBtn = screen.getByRole("button", { name: "Load 5t Metal Concentrate" });
    await fireEvent.click(loadBtn);
    expect(ok.submit).not.toHaveBeenCalled();
    const confirmLoadBtn = screen.getByRole("button", { name: "Confirm Buy 5t (1,000.00 Cr)" });
    await fireEvent.click(confirmLoadBtn);
    expect(ok.submit).toHaveBeenCalledWith("+market/buy #701=5 go max=100000");

    const passageText = document.querySelector("ul.passage-list")?.textContent ?? "";
    expect(passageText).toContain("[BEST SELL]");
    expect(passageText).toContain("Cargo ~3400cr (+1400cr net)");
    r1.unmount();

    // 2. Empty hold shows outbound arbitrage spread badge directly on passage row
    const empty = makeApp({ emptyHold: true });
    const r2 = render(ChartScreen, { props: { app: empty.app } });
    expect(document.querySelector("ul.passage-list")?.textContent).toContain("Load Metal Concentrate +100cr/t");
    r2.unmount();

    // 3. Underway & wrecked hulls suppress outbound trade arbitrage bar
    for (const opts of [{ underway: true }, { hullPct: 0 }]) {
      const blocked = makeApp(opts);
      const rB = render(ChartScreen, { props: { app: blocked.app } });
      expect(screen.queryByLabelText("outbound trade arbitrage")).toBeNull();
      rB.unmount();
    }

    // 4. Review B-63: bid_qty=12 caps Load qty at 12 even with large ask, hold, and credits; missing bulletin hides bar
    const capped = makeApp({ emptyHold: true });
    capped.app.tacsim!.trade.creditsMinor = 5_000_000;
    capped.app.tacsim!.trade.asks[0]!.quantity = 50;
    capped.app.tacsim!.trade.marketBulletins!.byGood["metals"]![0]!.bidQty = 12;
    const rCap = render(ChartScreen, { props: { app: capped.app } });
    const capBtn = screen.getByRole("button", { name: "Load 12t Metal Concentrate" });
    await fireEvent.click(capBtn);
    expect(capped.submit).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Buy 12t (2,400.00 Cr)" }));
    expect(capped.submit).toHaveBeenCalledWith("+market/buy #701=12 go max=240000");
    rCap.unmount();

    // 5. A price with cents: the button names all that is taken, and does not cut it to whole credits
    const cents = makeApp({ emptyHold: true });
    Object.assign(cents.app.tacsim!.trade.asks[0]!, { quantity: 3, unitPriceMinor: 24_060, unitPriceText: "240.60cr" });
    const rCents = render(ChartScreen, { props: { app: cents.app } });
    await fireEvent.click(screen.getByRole("button", { name: "Load 3t Metal Concentrate" }));
    const centsBtn = screen.getByRole("button", { name: "Confirm Buy 3t (721.80 Cr)" });
    expect(centsBtn.title).toContain("Confirm spending 721.80 Cr");
    await fireEvent.click(centsBtn);
    expect(cents.submit).toHaveBeenCalledWith("+market/buy #701=3 go max=72180");
    rCents.unmount();
  });

  it("Wave MR: Solar Chart renders Orbital Asteroid Mining Clusters ranked by live ore bids with guarded +helm/autopilot launch", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const bulletins = {
      publishedIcDay: 41,
      publishedIcSecs: 3_542_400,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        strategic_ore: [
          { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 82_000, bestBidText: "820.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
        ],
        carbon_ore: [
          { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 6_500, bestBidText: "65.00cr", bidQty: 300, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
        ],
      },
    };
    const stowage = {
      cargoKg: 20_000,
      cargoMaxKg: 100_000,
      cargoL: 20_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };

    const makeClusterApp = (opts: { docked?: boolean; hullPct?: number }) => {
      const submit = vi.fn();
      const app = {
        chart,
        quests,
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          spaceOrder: () => (opts.docked ? noOrder : opts.hullPct === 0 ? { ...orderOn, disabled: true } : orderOn),
          isAboardShip: true,
          selectedDestination: "stickney",
          goodsById: new Map(),
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          ambient: { port: opts.docked ? "ceres" : "", docked: Boolean(opts.docked), settledPad: false, ownStowage: stowage },
          trade: {
            hullId: "#995",
            hullPort: opts.docked ? "ceres" : "",
            creditsMinor: 100_000,
            stowage,
            marketBulletins: bulletins,
            voyage: null,
            asks: [],
          },
        },
        submit,
        focusComposer: vi.fn(),
      } as unknown as GameApp;
      return { app, submit };
    };

    // 1. Undocked in free-flight: Kirkwood 3:1 Gap ranks #1 (Strategic Ore 820cr/t, ~65600cr hold) and clicking Autopilot submits +helm/autopilot kirkwood_gap_3_1
    const spaceFlight = makeClusterApp({ docked: false });
    const r1 = render(ChartScreen, { props: { app: spaceFlight.app } });
    const panel = screen.getByLabelText("orbital asteroid mining clusters");
    const items = [...panel.querySelectorAll("li.cluster-item")];
    expect(items.length).toBe(4);
    expect(items[0]?.textContent).toContain("Kirkwood 3:1 Gap");
    expect(items[0]?.textContent).toContain("Strategic Ore 820cr/t @ Stickney Yards · ~65600cr hold (80t)");
    const apBtn = screen.getByRole("button", { name: "Autopilot to Kirkwood 3:1 Gap" }) as HTMLButtonElement;
    expect(apBtn.disabled).toBe(false);
    await fireEvent.click(apBtn);
    expect(spaceFlight.submit).toHaveBeenCalledWith("+helm/autopilot kirkwood_gap_3_1");
    r1.unmount();

    // 2. Docked at berth disables Autopilot with Undock First hint
    const docked = makeClusterApp({ docked: true });
    const r2 = render(ChartScreen, { props: { app: docked.app } });
    const dockedBtn = screen.getByRole("button", { name: "Autopilot to Kirkwood 3:1 Gap" }) as HTMLButtonElement;
    expect(dockedBtn.disabled).toBe(true);
    expect(dockedBtn.textContent).toContain("Undock First");
    r2.unmount();

    // 3. Wrecked hull disables Autopilot
    const wrecked = makeClusterApp({ docked: false, hullPct: 0 });
    const r3 = render(ChartScreen, { props: { app: wrecked.app } });
    const wreckedBtn = screen.getByRole("button", { name: "Autopilot to Kirkwood 3:1 Gap" }) as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    r3.unmount();
  });

  it("Wave NA: Orbital Mining Clusters panel displays live Prospecting License readiness and 1-click +license / +license/buy go actions", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const stowage = {
      cargoKg: 20_000,
      cargoMaxKg: 100_000,
      cargoL: 20_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    const makeLicApp = (standingLines: string[]) => {
      const submit = vi.fn();
      const app = {
        chart,
        quests,
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
        spaceOrder: () => noOrder,
          isAboardShip: true,
          selectedDestination: "stickney",
          goodsById: new Map(),
          accountStandingLines: standingLines,
          spaceFire: { hullPct: 100 },
          ambient: { port: "", docked: false, settledPad: false, ownStowage: stowage },
          trade: {
            hullId: "#996",
            hullPort: "",
            creditsMinor: 500_000,
            stowage,
            marketBulletins: null,
            voyage: null,
            asks: [],
          },
        },
        submit,
        focusComposer: vi.fn(),
      } as unknown as GameApp;
      return { app, submit };
    };

    // 1. Unchecked standing -> Check License submits +license
    const unchecked = makeLicApp([]);
    const r1 = render(ChartScreen, { props: { app: unchecked.app } });
    const licBar1 = screen.getByRole("status", { name: "prospecting license readiness" });
    expect(licBar1.textContent).toContain("License: Unchecked");
    await fireEvent.click(screen.getByRole("button", { name: "Check License" }));
    expect(unchecked.submit).toHaveBeenCalledWith("+license");
    r1.unmount();

    // 2. No license -> Review B-85: 2-click confirm before spending 2,500 cr on +license/buy go
    const noneLic = makeLicApp(["You hold no prospecting license. +license/buy takes one from the Freeport Registry."]);
    const r2 = render(ChartScreen, { props: { app: noneLic.app } });
    await fireEvent.click(screen.getByRole("button", { name: /Buy License \(2,500cr\)/i }));
    expect(noneLic.submit).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: /Confirm Buy License \(2,500cr\)/i }));
    expect(noneLic.submit).toHaveBeenCalledWith("+license/buy go");
    r2.unmount();

    // 3. Suspended license -> disabled button
    const susp = makeLicApp(["The Freeport Registry has suspended your prospecting license, account #42."]);
    const r3 = render(ChartScreen, { props: { app: susp.app } });
    const suspBtn = screen.getByRole("button", { name: "License Suspended" }) as HTMLButtonElement;
    expect(suspBtn.disabled).toBe(true);
    r3.unmount();

    // 4. Active license -> green Active badge with days left and no action button
    const active = makeLicApp(["Your prospecting license from the Freeport Registry, account #42: in force until 2095-07-01 (140 IC days left)."]);
    const r4 = render(ChartScreen, { props: { app: active.app } });
    const licBar4 = screen.getByRole("status", { name: "prospecting license readiness" });
    expect(licBar4.textContent).toContain("License: Active (140d left)");
    expect(screen.queryByRole("button", { name: /License/i })).toBeNull();
    r4.unmount();

    // 5. Review B-142: Preview state renders amber Quote badge + server fee/expiry detail (not red "Required" fallback)
    const preview = makeLicApp([
      "The Freeport Registry licenses you to prospect at its sites for 168 IC days, until 05-12 08:30, for 2500.00cr. To buy it, type: +license/buy go",
    ]);
    const r5 = render(ChartScreen, { props: { app: preview.app } });
    const licBar5 = screen.getByRole("status", { name: "prospecting license readiness" });
    expect(licBar5.className).toContain("warn");
    expect(licBar5.textContent).toContain("2500.00cr");
    expect(licBar5.textContent).toContain("05-12 08:30");
    r5.unmount();
  });

  it("Wave NP: Solar Chart filters orbital belts by Core/Frontier risk posture, flags Syndicate Risk, and offers 1-click Autopilot Best Belt", async () => {
    const chart = new ChartStore();
    chart.applyKeyframe(skyChartFixture());
    const quests = new QuestsStore();
    const submit = vi.fn();
    const stowage = {
      cargoKg: 40_000,
      cargoMaxKg: 100_000,
      cargoL: 48_000,
      cargoMaxL: 120_000,
      propellantKg: 50_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    const app = {
      chart,
      quests,
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        spaceOrder: () => orderOn,
        isAboardShip: true,
        selectedDestination: "stickney",
        goodsById: new Map(),
        accountStandingLines: [],
        spaceFire: { hullPct: 100 },
        ambient: { port: "", docked: false, settledPad: false, ownStowage: stowage },
        trade: {
          hullId: "#996",
          hullPort: "",
          creditsMinor: 500_000,
          stowage,
          marketBulletins: {
            publishedIcDay: 45,
            publishedIcSecs: 3_888_000,
            ageIcHours: 1,
            cadence: "daily",
            byGood: {
              strategic_ore: [
                {
                  venue: "stickney",
                  portId: "stickney",
                  portName: "Stickney Yards",
                  bestBidMinor: 82_000,
                  bestBidText: "820.00cr",
                  bidQty: 200,
                  bestAskMinor: null,
                  bestAskText: null,
                  askQty: 0,
                  isCurrentPort: false,
                },
              ],
              ice_ore: [
                {
                  venue: "ceres",
                  portId: "ceres",
                  portName: "Ceres Freeport",
                  bestBidMinor: 22_000,
                  bestBidText: "220.00cr",
                  bidQty: 150,
                  bestAskMinor: null,
                  bestAskText: null,
                  askQty: 0,
                  isCurrentPort: true,
                },
              ],
            },
          },
          voyage: null,
          asks: [],
        },
      },
      submit,
      focusComposer: vi.fn(),
    } as unknown as GameApp;

    const r = render(ChartScreen, { props: { app } });
    const panel = screen.getByLabelText("orbital asteroid mining clusters");

    // 1. Default All filter shows 4 belts, Syndicate Risk on Pallas Inclined Belt, Safe Commons on Ceres Halo, and Best Belt Kirkwood 3:1 Gap (~49200cr / 60t free)
    expect(panel.querySelectorAll("li.cluster-item").length).toBe(4);
    expect(panel.textContent).toContain("Syndicate Risk");
    expect(panel.textContent).toContain("Safe Commons");
    const bestBar = screen.getByRole("status", { name: "best orbital belt recommendation" });
    expect(bestBar.textContent).toContain("Kirkwood 3:1 Gap");
    expect(bestBar.textContent).toContain("~49200cr / 60t free");
    await fireEvent.click(within(bestBar).getByRole("button", { name: "Autopilot Best (Kirkwood 3:1 Gap)" }));
    expect(submit).toHaveBeenCalledWith("+helm/autopilot kirkwood_gap_3_1");

    // 2. Core filter narrows to 1 safe Core belt (Ceres Halo) and Autopilot Best dispatches +helm/autopilot ceres_halo
    submit.mockClear();
    const filters = screen.getByRole("group", { name: "filter orbital clusters by zone" });
    await fireEvent.click(within(filters).getByRole("button", { name: "Core (1)" }));
    expect(panel.querySelectorAll("li.cluster-item").length).toBe(1);
    expect(bestBar.textContent).toContain("Ceres Halo");
    expect(bestBar.textContent).toContain("Safe Commons");
    await fireEvent.click(within(bestBar).getByRole("button", { name: "Autopilot Best (Ceres Halo)" }));
    expect(submit).toHaveBeenCalledWith("+helm/autopilot ceres_halo");

    // 3. Frontier filter narrows to 3 Frontier belts
    await fireEvent.click(within(filters).getByRole("button", { name: "Frontier (3)" }));
    expect(panel.querySelectorAll("li.cluster-item").length).toBe(3);
    r.unmount();
  });

  it("Review B-208: Best Belt ranking factors transit distance/fuel from current body and ChartScreen uses canonical port labels", async () => {
    const { evaluateOrbitalMiningClusters } = await import("$lib/tacsim/trade");
    const equalBulletins = {
      marketBulletins: {
        publishedIcDay: 10,
        publishedIcSecs: 0,
        ageIcHours: 1,
        cadence: "daily" as const,
        byGood: {
          metal_ore: [
            {
              venue: "ceres",
              portId: "ceres",
              portName: "Ceres Freeport",
              bestBidMinor: 15_000,
              bestBidText: "150.00cr",
              bidQty: 100,
              bestAskMinor: null,
              bestAskText: null,
              askQty: 0,
              isCurrentPort: false,
            },
          ],
          strategic_ore: [
            {
              venue: "stickney",
              portId: "stickney",
              portName: "Stickney Yards",
              bestBidMinor: 15_000,
              bestBidText: "150.00cr",
              bidQty: 100,
              bestAskMinor: null,
              bestAskText: null,
              askQty: 0,
              isCurrentPort: false,
            },
          ],
        },
      },
    };
    const stowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 80_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 30,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    // When at Titan with expensive fuel to Ceres, Saturn B-Ring Edge (0 transit) outranks distant Ceres belts
    const fromTitan = evaluateOrbitalMiningClusters(equalBulletins, stowage, {
      currentBodyId: "titan",
      routes: [
        { to: "ceres", body: "ceres", loaded: { totalSeconds: 18_000, burnTonnes: 40 } },
        { to: "pallas", body: "pallas", loaded: { totalSeconds: 20_000, burnTonnes: 45 } },
      ],
    });
    expect(fromTitan[0]?.clusterId).toBe("saturn_b_ring_edge");
    expect(fromTitan[0]?.transitSeconds).toBe(0);
    // When at Ceres with expensive fuel to Titan, Ceres belts outrank Saturn B-Ring Edge
    const fromCeres = evaluateOrbitalMiningClusters(equalBulletins, stowage, {
      currentBodyId: "ceres",
      routes: [
        { to: "titan", body: "titan", loaded: { totalSeconds: 18_000, burnTonnes: 40 } },
        { to: "pallas", body: "pallas", loaded: { totalSeconds: 5_000, burnTonnes: 10 } },
      ],
    });
    expect(["ceres_halo", "kirkwood_gap_3_1"]).toContain(fromCeres[0]?.clusterId);
    expect(fromCeres[fromCeres.length - 1]?.clusterId).toBe("saturn_b_ring_edge");
  });
});
