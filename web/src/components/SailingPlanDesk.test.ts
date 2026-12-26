// @vitest-environment jsdom
// The filed sailing plan in the trade window (doc 53 unit CL.33), against the server's own sample files.
import { cleanup, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { sampledHulls } from "$lib/fixtures/hulls";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const PLAN = "/hulls/rows/0/orders_plan";

async function opened(...of: Parameters<typeof sampledHulls>) {
  const server = new RecordedServer();
  const holds = (...now: Parameters<typeof sampledHulls>): void => {
    const view = sampledHulls(...now);
    if (view.state === "data") server.frames["port.fleet"] = { ...server.frames["port.fleet"], ...view.frame, params: { sections: ["hulls"] } };
  };
  holds(...of);
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  const pass = async (ms = GATHER_MS + LATENCY_MS + 10): Promise<void> => {
    await tick();
    await vi.advanceTimersByTimeAsync(ms);
    await tick();
  };
  await pass();
  const desk = () => within(screen.getByLabelText("filed sailing plan orders"));
  const press = async (name: string, of = desk()): Promise<void> => {
    of.getByRole("button", { name }).click();
    await tick();
  };
  const readsOfHulls = (): number => server.asked.filter((ask) => ask.feed === "port.fleet").length;
  return { server, holds, pass, desk, press, readsOfHulls, step: (id: number) => within(desk().getByRole("group", { name: `order ${id}` })) };
}

it("shows where each step runs and why it waits, and sends no command for it", async () => {
  const { server, desk, step } = await opened("port_fleet_plan");
  expect(desk().getByText("Sailing plan of the Passenger Moth, revision 3: running. 3 of 16 steps.")).toBeTruthy();
  expect(step(1).getByText("at Stickney Yards · runs on the next tick")).toBeTruthy();
  expect(step(1).getByText("As things stand, it would buy 2 at 450.00cr each from Kasei Metals.")).toBeTruthy();
  expect(step(3).getByText("at Stickney Yards · waits for order 2")).toBeTruthy();
  expect(server.commands).toEqual([]);
});

it("says why she stopped, and that no port is known for a departure", async () => {
  const server = new RecordedServer();
  server.frames["port.trade"] = { ...server.frames["port.trade"], venue: null, venue_label: "", port_name: "" };
  server.frames["port.passage"] = { ...server.frames["port.passage"], destinations: [], from: null, passage: null };
  const { frame } = sampledHulls("port_fleet_stopped") as { frame: Record<string, unknown> };
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], ...frame, params: { sections: ["hulls"] } };
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: () => {} } });
  await tick();
  await vi.advanceTimersByTimeAsync(GATHER_MS + LATENCY_MS + 10);
  await tick();
  expect(screen.getByLabelText("why she stopped").textContent).toBe("carrier hull disabled into an open-epoch derelict");
  expect(screen.getByRole("heading", { level: 2 }).textContent).toBe("SAILING PLAN & ROUTE");
  for (const name of ["File Sailing Plan", "Clear & Undock"]) {
    expect((screen.getByRole("button", { name }) as HTMLButtonElement).disabled).toBe(true);
  }
  expect(screen.getAllByText("No port is known that she can clear for.")).toHaveLength(1);
  cleanup();

  await opened("port_fleet_plan");
  expect(screen.queryByLabelText("why she stopped")).toBeNull();
  expect(screen.getByRole("heading", { level: 2 }).textContent).not.toBe("SAILING PLAN & ROUTE");
});

it("moves, skips and strikes by the gates, and reads the plan again after each", async () => {
  const { server, pass, press, step, readsOfHulls } = await opened("port_fleet_plan");
  expect((step(1).getByRole("button", { name: "Up" }) as HTMLButtonElement).disabled).toBe(true);
  await press("Down", step(1));
  await pass();
  expect(readsOfHulls()).toBe(2);
  await press("Skip", step(2));
  expect(server.commands).toEqual(["+ship/order move 1=2"]);
  await press("Skip", step(2));
  await press("Strike", step(3));
  expect(server.commands).toEqual(["+ship/order move 1=2", "+ship/order skip 2"]);
  await press("Confirm Strike", step(3));
  expect(server.commands.at(-1)).toBe("+ship/order del 3");
  await pass();
  expect(readsOfHulls()).toBe(3);
});

it("asks before a move that puts a departure first, and before no other one", async () => {
  const { server, holds, pass, press, step } = await opened("port_fleet_plan");
  const { frame } = sampledHulls("port_fleet_plan") as { frame: Record<string, unknown> };
  const row = (frame["hulls"] as { rows: { orders_plan: { steps: { rows: Record<string, unknown>[] } } }[] }).rows[0]!;
  const kinds = row.orders_plan.steps.rows.map((it) => (it["what"] as Record<string, unknown>)["kind"]);
  expect(kinds[2]).toBe("depart");
  await press("Up", step(3));
  expect(server.commands).toEqual(["+ship/order move 3=2"]);

  holds("port_fleet_plan", { [`${PLAN}/steps/rows/1/what`]: { kind: "depart" }, [`${PLAN}/steps/rows/1/summary`]: "depart for Ceres" });
  await press("Refresh");
  await pass();
  for (const [name, id, line] of [["Up", 2, "+ship/order move 2=1"], ["Down", 1, "+ship/order move 1=2"]] as const) {
    const before = server.commands.length;
    await press(name, step(id));
    expect(server.commands).toHaveLength(before);
    expect(screen.getAllByRole("status").map((it) => it.textContent).join(" ")).toContain('puts "depart for Ceres" first, and she leaves when it is due');
    await press(`Confirm ${name}`, step(id));
    expect(server.commands.slice(before)).toEqual([line]);
  }
});

it("turns every button off with the server's reason when the ship is out of reach", async () => {
  const { server, desk, press, step } = await opened("port_fleet_held");
  const reason = "You file the Salt Moth's sailing plan aboard her, or in the port where she is docked.";
  expect(desk().getByText(`Resume, Clear, Up, Down, Skip, Strike: ${reason}`)).toBeTruthy();
  expect(step(1).getByText("at a port that nobody can name yet · held: The hold is full.")).toBeTruthy();
  await press("Skip", step(1));
  await press("Resume");
  await press("+ Auto-Refuel & Stores");
  expect(server.commands).toEqual([]);
  // The builder of a step says it too.
  expect(desk().getByText(reason)).toBeTruthy();
});

it("files nothing before the plan was read, and does so once it was", async () => {
  const { server, desk, press, pass, holds } = await opened("port_fleet_plan", {}, [PLAN]);
  expect(desk().getAllByText("Whether a sailing plan is filed for the Passenger Moth is unknown.")).toHaveLength(2);
  await press("+ Auto-Refuel & Stores");
  expect(server.commands).toEqual([]);
  holds("port_fleet_plan");
  await press("Refresh");
  await pass();
  await press("+ Auto-Refuel & Stores");
  expect(server.commands).toEqual(["+ship/order check buy propellant fill short=partial; buy provisions fill short=partial"]);
});

it("reads the forecasts once more when the server says from when", async () => {
  const from = Number(sample("port_fleet_plan.json")["now_utc"]) + 2;
  const { pass, readsOfHulls, holds } = await opened("port_fleet_plan", { [`${PLAN}/forecasts_from_utc`]: from });
  await pass(1_500);
  expect(readsOfHulls()).toBe(1);
  holds("port_fleet_plan");
  await pass(1_000);
  expect(readsOfHulls()).toBe(2);
  await pass(60_000);
  expect(readsOfHulls()).toBe(2);
});
