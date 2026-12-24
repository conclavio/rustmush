// @vitest-environment jsdom
// The bay desk on the Works & Yard tab against a recorded server (doc 53 unit CL.35). What its lines say is in
// `bayDesk.test.ts`. This holds what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { bayJob, bayRow, list } from "$lib/fixtures/heldFeeds";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Frame = Record<string, unknown>;

const UNJAM = bayJob("unjam:turret.cannon", 15);
const REARM = bayJob("rearm:turret.cannon", 30);
const names = (what: string, price: string): string => `Confirm: Order ${what} for ${price}, in 0h30 IC time`;

let server: RecordedServer;

const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};

/** The rows that the server answers with. A request for one hull gets hers alone. */
function rows(...hulls: Frame[]): void {
  server.frames["port.industry"]!["bay"] = list(...hulls);
  server.named["hull_id"] = { ...server.frames["port.industry"]!, bay: list(hulls[1] ?? hulls[0]!) };
}

async function openDesk(...hulls: Frame[]): Promise<HTMLElement> {
  if (hulls.length > 0) rows(...hulls);
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
  return screen.getByLabelText("ship bay and ordnance");
}

const lineWith = (desk: HTMLElement, text: string): HTMLElement =>
  [...desk.querySelectorAll<HTMLElement>(".bay-job-row")].find((row) => row.textContent?.includes(text))!;
const button = (at: HTMLElement, name: string | RegExp = /./): HTMLButtonElement => within(at).getByRole("button", { name });

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("the bay desk", () => {
  // B-529: `damage_summary` told of the inner structure alone.
  it("calls a ship with whole structure, no armor and a jammed mount damaged", async () => {
    const desk = await openDesk(
      bayRow(
        {
          sections: [{ section: "hull", condition: "intact", points: 40, points_max: 100 }],
          components: [{ component: "turret.cannon", section: "hull", condition: "jammed", rounds: null, rounds_max: null, part: null, can_strip: true }],
        },
        UNJAM,
      ),
    );
    expect(desk.textContent).toContain("Condition: operational, needs repair.");
    expect(lineWith(desk, "hull: intact, 40/100 points").querySelector(".warn-txt")).not.toBeNull();
    expect(lineWith(desk, "turret.cannon on hull: jammed").querySelector(".warn-txt")).not.toBeNull();
    expect(server.commands).toEqual([]);
  });

  it("orders one of two jobs on one mount, after a second press that names its price, and once", async () => {
    const desk = await openDesk(bayRow({}, UNJAM, REARM));
    const order = button(lineWith(desk, "unjam turret.cannon"));
    await fireEvent.click(order);
    expect(server.commands).toEqual([]);
    expect(order.textContent?.trim()).toBe(names("unjam turret.cannon", "15.00cr"));
    await fireEvent.click(order);
    expect(server.commands).toEqual(["+bay/order #77=unjam:turret.cannon"]);
    // Nothing more goes out until the bay was read again, whatever is pressed.
    expect(order.textContent?.trim()).toBe("Sent — waiting for the game");
    for (const act of within(desk).getAllByRole<HTMLButtonElement>("button", { name: /^Sent/ })) {
      expect(act.disabled).toBe(true);
      await fireEvent.click(act);
      await fireEvent.click(act);
    }
    expect(server.commands).toHaveLength(1);
    await pass();
    const asked = server.asked.filter(({ feed }) => feed === "port.industry");
    expect(asked).toEqual([{ feed: "port.industry", params: { sections: ["bay"] } }]);
    expect(order.textContent?.trim()).toBe("Order");
  });

  it("asks anew when the price has changed under the first press", async () => {
    const desk = await openDesk(bayRow({}, UNJAM));
    const order = button(lineWith(desk, "unjam turret.cannon"));
    await fireEvent.click(order);
    rows(bayRow({}, bayJob("unjam:turret.cannon", 900)));
    server.change("port.industry/bay");
    await pass();
    expect(order.textContent?.trim()).toBe("Order");
    await fireEvent.click(order);
    expect(server.commands).toEqual([]);
    expect(order.textContent?.trim()).toBe(names("unjam turret.cannon", "900.00cr"));
  });

  it("puts the picked jobs into one order", async () => {
    const desk = await openDesk(bayRow({}, UNJAM, REARM, bayJob("armor:hull", 120)));
    const work = screen.getByRole("group", { name: "Work" });
    await fireEvent.click(within(work).getByRole("checkbox", { name: /^Pick unjam/ }));
    await fireEvent.click(within(work).getByRole("checkbox", { name: /^Pick armor/ }));
    const order = button(work, "Order the picked (2)");
    await fireEvent.click(order);
    await fireEvent.click(order);
    expect(server.commands).toEqual(["+bay/order #77=unjam:turret.cannon,armor:hull"]);
    await pass();
    expect(within(desk).queryByRole("button", { name: /picked/ })).toBeNull();
  });

  it("shows what the workshop pays for a hull before she is broken up", async () => {
    const desk = await openDesk(bayRow({ scrap: { can_scrap: true, scrap_blocked_text: null, credit_minor: 1_234_500, credit_text: "12345.00cr" } }));
    const scrap = lineWith(desk, "Her hull: the workshop pays 12345.00cr");
    await fireEvent.click(button(scrap));
    expect(server.commands).toEqual([]);
    expect(button(scrap).textContent?.trim()).toBe("Confirm: Break her up for good, and get 12345.00cr");
    await fireEvent.click(button(scrap));
    expect(server.commands).toEqual(["+bay/scrap #77"]);
  });

  it("takes her out of a bay and puts her back on one press", async () => {
    const target = { hull_id: "#3", hull_name: "Salt Moth", can_stow: true, stow_blocked_text: null };
    const desk = await openDesk(bayRow({ can_berth: true, berth_blocked_text: null, stow_targets: [target] }));
    await fireEvent.click(button(lineWith(desk, "Her berth")));
    await pass();
    await fireEvent.click(button(lineWith(desk, "A carrier for her: Salt Moth (#3)")));
    expect(server.commands).toEqual(["+bay/berth #77", "+bay/stow #77=#3"]);
  });

  it("is off with the words of the command where the gate is shut", async () => {
    const why = "The work draws 10 ammo_he_105 from the carrier's hold, which carries 4.";
    const desk = await openDesk(bayRow({}, { ...REARM, can_order: false, order_blocked_text: why }));
    const line = lineWith(desk, "rearm turret.cannon");
    expect(button(line).disabled).toBe(true);
    expect(line.textContent).toContain(why);
    expect(within(line).queryByRole("checkbox")).toBeNull();
  });

  it("asks for the whole row of another hull by her number, and says when the list was cut", async () => {
    const other = bayRow({ hull_id: "#12", hull_name: "Dunnage", mark: "RIG-02" }, UNJAM);
    rows(bayRow(), other);
    server.frames["port.industry"]!["bay"] = { ...list(bayRow(), { ...other, quote: null }), total: 5, truncated: true };
    const desk = await openDesk();
    expect(desk.textContent).toContain("3 more not shown.");
    await fireEvent.click(button(desk, "Dunnage (#12)"));
    await pass();
    expect(server.asked).toContainEqual({ feed: "port.industry", params: { sections: ["bay"], hull_id: "#12" } });
    expect(within(desk).getByRole("heading", { level: 3 }).textContent).toContain("Dunnage (#12)");
    await fireEvent.click(button(lineWith(desk, "unjam turret.cannon")));
    await fireEvent.click(button(lineWith(desk, "unjam turret.cannon")));
    expect(server.commands).toEqual(["+bay/order #12=unjam:turret.cannon"]);

    const box = screen.getByLabelText("bay hull target");
    await fireEvent.change(box, { target: { value: "rig-02" } });
    await pass();
    expect(within(desk).getByRole("heading", { level: 3 }).textContent).toContain("Dunnage (#12)");
    await fireEvent.change(box, { target: { value: "Nobody" } });
    expect(desk.textContent).toContain("No hull here has that name. Write her number, as #77.");
  });

  // The cards beside the desk are of the hull that the desk is on, never of the first of the list in her place.
  it("orders nothing for another hull when nobody here has the name", async () => {
    await openDesk(bayRow({}, UNJAM));
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    const budget = screen.getByLabelText("bay repair budget");
    expect(budget.textContent).toContain("jobs of Phoenix (#77) go into one order");
    expect(screen.getByRole("button", { name: "Order the picked (1)" })).toBeTruthy();
    await fireEvent.change(screen.getByLabelText("bay hull target"), { target: { value: "Nobody" } });
    expect(budget.textContent).toContain("What her work costs is unknown.");
    expect(screen.queryByRole("button", { name: "Order the picked (1)" })).toBeNull();
    const spares = screen.getByLabelText("field repair bale and workshop spares planner");
    expect(spares.querySelector(".badge")?.textContent).toContain("Bale Unknown");
    expect(spares.querySelector(".badge")?.getAttribute("data-tone")).toBe("neutral");
  });

  it("shows no empty bay for a lost answer, and says when there is no hull", async () => {
    server.refusal = "You're doing that too fast.";
    const desk = await openDesk();
    expect(desk.textContent).toContain("You're doing that too fast.");
    expect(desk.textContent).not.toContain("No ship and no rig");
    server.refusal = null;
    server.frames["port.industry"]!["bay"] = list();
    await fireEvent.click(button(desk, "Refresh Bay"));
    await pass();
    expect(desk.textContent).toContain("No ship and no rig of yours is here.");
    delete (server.frames["port.industry"]!["bay"] as Frame)["rows"];
    await fireEvent.click(button(desk, "Refresh Bay"));
    await pass();
    expect(desk.textContent).toContain("What is in this list is unknown.");
  });

  it("takes a key that is held down for one press", async () => {
    const desk = await openDesk(bayRow({}, UNJAM));
    const order = button(lineWith(desk, "unjam turret.cannon"));
    // A browser clicks the button for each of these that nobody stops.
    expect(await fireEvent.keyDown(order, { key: "Enter" })).toBe(true);
    expect(await fireEvent.keyDown(order, { key: "Enter", repeat: true })).toBe(false);
    expect(await fireEvent.keyDown(screen.getByLabelText("bay hull target"), { key: "Enter", repeat: true })).toBe(true);
  });
});
