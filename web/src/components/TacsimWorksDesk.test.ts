// @vitest-environment jsdom
// The works, the yard, the fitting shop and the register on the Works & Yard tab against a recorded server (doc 53 unit
// CL.36). What their lines say is in `worksDesk.test.ts`. This holds what they ask for and what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimWorldModal from "./TacsimWorldModal.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Frame = Record<string, any>;

let server: RecordedServer;
const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const industry = (): Frame => server.frames["port.industry"]!;
const button = (box: HTMLElement, name: string | RegExp): HTMLButtonElement => within(box).getByRole<HTMLButtonElement>("button", { name });

async function openTab(): Promise<HTMLElement> {
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await pass();
  return screen.getByLabelText("works and yard");
}
/** The sections that were asked for of a feed, with the parameters beside them. */
const asked = (feed: string): Frame[] => server.asked.filter((ask) => ask.feed === feed).map(({ params }) => params);

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("the works and the yard", () => {
  it("ask for their sections and send no command", async () => {
    const desk = await openTab();
    expect(server.commands).toEqual([]);
    expect(asked("port.industry")).toEqual([{ sections: ["facilities", "bay"] }, { sections: ["orders"], include_closed: true }]);
    expect(desk.textContent).toContain("The works: Yard Maintenance Spine, 2 of 2 slots free, booking fee 847.00cr.");
    expect(within(desk).getByRole("group", { name: "Order 170: fittings x1 at the works" })).toBeTruthy();
  });

  it("collects all once while the run goes out", async () => {
    const orders = industry()["orders"] as Frame;
    const [row] = orders.rows as Frame[];
    const ready = { ...row, phase: "delivered", can_collect: true, at_current_port: true, front: "works" };
    industry()["orders"] = { ...orders, rows: [{ ...ready, id: 1 }, { ...ready, id: 2 }] };
    const desk = await openTab();
    const all = () => button(desk, "Collect All Ready (2)");
    // Two clicks before the window is drawn again.
    const both = all();
    both.click();
    both.click();
    // Nor does one order go beside the run: its refusal would end the run.
    const singles = () => within(desk).getAllByRole<HTMLButtonElement>("button", { name: "Collect" });
    singles()[1]!.click();
    await pass();
    expect(all().disabled).toBe(true);
    expect(singles().map(({ disabled }) => disabled)).toEqual([true, true]);
    expect(server.commands).toEqual(["+works/collect 1"]);
    server.app.tacsim.batch.stop(null);
    await tick();
    expect(all().disabled).toBe(false);
    expect(singles().map(({ disabled }) => disabled)).toEqual([false, false]);
  });

  // The done test of CL.36: three units in one order, with the fee and the days that the order then takes (B-531).
  it("show what three runs take in one order, and book them on the second press", async () => {
    server.named["recipe"] = sample("port_industry_recipe.json");
    const row = (server.named["recipe"]["recipes"] as Frame)["yard"].rows[0] as Frame;
    Object.assign(row, { recipe: "fittings", fund: null });
    Object.assign(row["quote"], { quantity: 3, ic_days: 1, fee_minor: 79_400, fee_text: "794.00cr", booking_fee_text: "847.00cr" });
    server.named["recipe"]["recipes"] = { works: { rows: [row], total: 1, truncated: false }, yard: null };
    const desk = await openTab();
    await fireEvent.input(screen.getByLabelText("works batch quantity"), { target: { value: "3" } });
    const table = screen.getByRole("heading", { name: /^Port Works/ }).closest("section")!;
    server.asked.length = 0;
    await fireEvent.click(within(table).getAllByRole("button", { name: "Quote 3x" })[0]!);
    await pass();
    expect(asked("port.industry")).toEqual([{ sections: ["recipes"], recipe: expect.any(String), quantity: 3 }]);
    const quote = within(desk).getByRole("group", { name: "What an order takes: fittings x3" });
    expect(quote.textContent).toContain("Fee 794.00cr, booking fee 847.00cr, 1 IC day");
    const book = button(quote, "Book");
    await fireEvent.click(book);
    expect(server.commands).toEqual([]);
    expect(book.textContent).toContain("Confirm: Book fittings x3: a booking fee of 847.00cr now and a fee of 794.00cr when the work starts, in 1 IC day");
    await fireEvent.click(book);
    await fireEvent.click(book);
    expect(server.commands).toEqual(["+works/order fittings 3"]);
  });

  it("name the seller and the price before a bill is paid", async () => {
    const line = industry()["orders"].rows[0].bill[1] as Frame;
    line["next_purchase"].offer = "open";
    const desk = await openTab();
    expect(desk.textContent).toContain("carbon ore, run-of-mine: 0 of 1 delivered. Next: 1 from Stickney Yards for 60.00cr");
    const pay = button(desk, "Pay Bill");
    await fireEvent.click(pay);
    expect(server.commands).toEqual([]);
    expect(pay.textContent?.trim()).toBe("Confirm: Buy 1 of carbon ore, run-of-mine from Stickney Yards for 60.00cr");
    await fireEvent.click(pay);
    expect(server.commands).toEqual(["+works/buy 170=carbon_ore"]);
    // It went out once, and the list is read again.
    expect(pay.disabled).toBe(true);
    await pass();
    expect(button(desk, "Pay Bill").disabled).toBe(false);
  });

  it("have a good listed on the second press, which says so", async () => {
    const desk = await openTab();
    const list = button(desk, "List It");
    await fireEvent.click(list);
    expect(server.commands).toEqual([]);
    expect(list.textContent?.trim()).toBe("Confirm: Have Stickney Yards list 1 of carbon ore, run-of-mine for you at 60.00cr each");
    await fireEvent.click(list);
    expect(server.commands).toEqual(["+works/buy 170=carbon_ore"]);
    expect(list.textContent?.trim()).toBe("Sent — waiting for the game");
  });

  it("ask anew when the price has changed under the first press", async () => {
    const line = industry()["orders"].rows[0].bill[1] as Frame;
    line["next_purchase"].offer = "open";
    const desk = await openTab();
    await fireEvent.click(button(desk, "Pay Bill"));
    Object.assign(line["next_purchase"], { total_minor: 9_000, total_text: "90.00cr" });
    server.change("port.industry/orders");
    await pass();
    await fireEvent.click(button(desk, "Pay Bill"));
    expect(server.commands).toEqual([]);
    expect(desk.textContent).toContain("Confirm: Buy 1 of carbon ore, run-of-mine from Stickney Yards for 90.00cr");
  });

  it("show the finished orders on a press, and why an answer failed", async () => {
    industry()["orders"].rows[0].closed = "collected";
    const desk = await openTab();
    expect(desk.textContent).not.toContain("Finished orders169");
    await fireEvent.click(button(desk, "Show Finished orders"));
    expect(within(desk).getByRole("group", { name: "Finished orders" }).textContent).toContain("Order 170: fittings x1 at the works: collected.");
    server.refusal = "You're doing that too fast.";
    await fireEvent.click(button(desk, "Refresh Works"));
    await pass();
    expect(desk.textContent).toContain("You're doing that too fast.");
  });
});

describe("the fitting shop and the register", () => {
  beforeEach(() => {
    industry()["core_shop"] = sample("port_industry_core_shop.json")["core_shop"];
    server.frames["port.operations"]!["end_user"] = sample("port_operations_end_user.json")["end_user"];
  });

  it("are read when the shop is opened, and an order of a core names its price", async () => {
    await openTab();
    expect(screen.queryByLabelText("governed core shop")).toBeNull();
    server.asked.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: "Core Shop" }));
    await pass();
    expect(asked("port.industry")).toEqual([{ sections: ["core_shop"] }]);
    expect(asked("port.operations")).toEqual([{ sections: ["end_user"] }]);
    const shop = screen.getByLabelText("governed core shop");
    const order = within(within(shop).getByRole("group", { name: "Cores to order" })).getAllByRole<HTMLButtonElement>("button", { name: "Order" });
    expect(order.map(({ disabled }) => disabled)).toEqual([false, false, true]);
    await fireEvent.click(order[1]!);
    expect(server.commands).toEqual([]);
    expect(order[1]!.textContent?.trim()).toBe("Confirm: Order a Class II core for 8000.00cr, made in 48 IC hours");
    await fireEvent.click(order[1]!);
    expect(server.commands).toEqual(["+core/buy II go"]);
  });

  it("open from the cards of the profit advisor, whose quotes show on the works desk", async () => {
    const desk = await openTab();
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    await fireEvent.click(screen.getAllByRole("button", { name: "Core Shop" }).at(-1)!);
    expect(screen.getByLabelText("governed core shop")).toBeTruthy();
    server.asked.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: "Quote Module" }));
    await pass();
    expect(asked("port.industry")).toContainEqual({ sections: ["recipes"], recipe: expect.stringMatching(/^module_/), quantity: 1 });
    expect(within(desk).getByRole("group", { name: /^What an order takes/ })).toBeTruthy();
    expect(server.commands).toEqual([]);
  });

  it("offer a core to one player, and never without a price", async () => {
    await openTab();
    await fireEvent.click(screen.getByRole("button", { name: "Core Shop" }));
    await pass();
    const form = within(screen.getByLabelText("governed core shop")).getByRole("group", { name: "Offer a core to one player" });
    expect(button(form, "Offer").disabled).toBe(true);
    expect(form.textContent).toContain("Name the core, the buyer and a price in credits.");
    await fireEvent.input(screen.getByLabelText("core offer target"), { target: { value: "902" } });
    await fireEvent.input(screen.getByLabelText("core offer buyer"), { target: { value: "Vex" } });
    expect(button(form, "Offer").disabled).toBe(true);
    await fireEvent.input(screen.getByLabelText("core offer price credits"), { target: { value: "1200.50" } });
    await fireEvent.click(button(form, "Offer"));
    await fireEvent.click(button(form, "Confirm: Offer #902 to Vex for 1200.50cr"));
    expect(server.commands).toEqual(["+core/offer #902=Vex price=120050"]);
  });

  it("show the same register in the World window, which sends nothing when it opens", async () => {
    server.app.tacsim.openModal("world");
    render(TacsimWorldModal, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd), onClose: () => {} } });
    await fireEvent.click(screen.getByRole("button", { name: /^Record/ }));
    await pass();
    expect(server.commands).toEqual([]);
    const card = screen.getByRole("group", { name: "Class III end user" });
    await fireEvent.click(button(card, "Register"));
    expect(server.commands).toEqual([]);
    await fireEvent.click(button(card, "Confirm: Register as a Class III end user for 2500.00cr, once"));
    expect(server.commands).toEqual(["+enduser/apply go"]);
  });
});
