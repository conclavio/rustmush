// @vitest-environment jsdom
// The trade windows, driven by a frame that the server writes (review 53a).

import { cleanup, fireEvent, screen, within } from "@testing-library/svelte";
import { render } from "$lib/fixtures/passages";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { GameApp } from "$lib/game.svelte";
import { buildLockerEconomicsAdvisor } from "$lib/tacsim/economy";
import { decodePortTradeFeed, emptyPortTradeSnapshot, LOCKER_UNREAD } from "$lib/tacsim/tradePlans";

type Json = Record<string, unknown>;

/** The hold holds 5 t of metals (2 t loose) and a part; the locker holds 12 t of metals (9 t loose). */
function open(modal: "trade" | "inventory", change: (frame: Json) => void = () => {}) {
  const frame = JSON.parse(
    readFileSync(resolve(__dirname, "../lib/fixtures/port/port_trade.json"), "utf-8"),
  ) as Json;
  const stowage = (frame["ship"] as Json)["stowage"] as Json;
  const metals = (stowage["items"] as Json[])[0]!;
  const unknown = { avg_cost_minor: null, avg_cost_text: null, total_cost_minor: null, total_cost_text: null, cost_source: "unknown" };
  // The sample's ship is on a Co-op charter. Here she is the player's own, and what sells is read from the listings below.
  stowage["charter_locked"] = false;
  stowage["stays_aboard"] = null;
  delete metals["bid_here"];
  stowage["items"] = [
    { ...metals, qty: 5, movable_qty: 2, ...unknown },
    { ...metals, good: "tacsim.part.plant.light_mk1", label: "light plant", qty: 1, movable_qty: 0, ...unknown },
  ];
  frame["locker"] = {
    ...(frame["locker"] as Json),
    open: true,
    vault_id: 77,
    items: [{ ...metals, qty: 12, movable_qty: 9, avg_cost_minor: 10_000, avg_cost_text: "100.00cr", total_cost_minor: 120_000 }],
  };
  const bid = (frame["listings"] as Json[]).find((row) => row["side"] === "bid")!;
  frame["listings"] = [
    { ...bid, id: 134, good: "metals", shop: "metals", good_label: "metal concentrate", available_qty: 40, unit_price_minor: 20_000, net_unit_minor: 20_000, price_text: "200.00cr" },
  ];
  change(frame);
  const onCmd = vi.fn();
  const app = new GameApp();
  app.tacsim.trade = decodePortTradeFeed(frame, new Map(), emptyPortTradeSnapshot());
  app.tacsim.activeModal = modal;
  const sell = vi.spyOn(app.tacsim, "sellListing").mockReturnValue(undefined as never);
  render(TacsimPortModals, { props: { app, onCmd } });
  return { app, onCmd, sell };
}

afterEach(cleanup);

describe("a sale from the locker (B-092)", () => {
  const max = async (): Promise<void> => {
    await fireEvent.click(screen.getByRole("button", { name: "Max sell quantity for metal concentrate" }));
  };
  const profit = (): string => document.querySelector(".bid-rev")?.closest(".lrow")?.querySelector(".pnl-pill")?.textContent ?? "";

  const personal = (frame: Json): void => {
    // The port takes 4 percent of a sale into a person's bid, and the server has taken it off.
    Object.assign((frame["listings"] as Json[])[0]!, { is_personal: true, net_unit_minor: 19_200 });
  };

  it("is sized and priced by the locker's loose stock, and a sale from the hold by the hold's", async () => {
    const { sell } = open("trade", personal);
    await max();
    await fireEvent.click(screen.getByRole("button", { name: "Sell 2" }));
    expect(sell).toHaveBeenLastCalledWith(expect.objectContaining({ listingId: 134 }), 2, false, null);
    expect(profit()).toBe("Cost unknown");

    await fireEvent.click(screen.getByRole("button", { name: "From Locker (#77)" }));
    await max();
    await fireEvent.click(screen.getByRole("button", { name: "Sell 9 (Locker)" }));
    expect(sell).toHaveBeenLastCalledWith(expect.objectContaining({ listingId: 134 }), 9, false, 77);
    expect(profit()).toBe("Est. +828.00 Cr profit");
  });

  it("is not offered to a port house, which buys from a docked hold only", async () => {
    open("trade");
    await fireEvent.click(screen.getByRole("button", { name: "From Locker (#77)" }));
    const button = screen.getByRole("button", { name: "Hold Only" }) as HTMLButtonElement;
    expect(button.disabled).toBe(true);
    expect(button.title).toContain("A port house buys only from a hold docked here");
    expect((screen.getByRole("button", { name: "Max sell quantity for metal concentrate" }) as HTMLButtonElement).disabled).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "From Hold" }));
    expect((screen.getByRole("button", { name: "Sell 1" }) as HTMLButtonElement).disabled).toBe(false);
  });

  it("has a button in the locker desk for a player's own bid alone", async () => {
    open("inventory");
    await fireEvent.click(screen.getByRole("button", { name: /^Port Locker/ }));
    expect(screen.queryByRole("button", { name: "Sell Locker" })).toBeNull();
    cleanup();
    const { sell } = open("inventory", personal);
    await fireEvent.click(screen.getByRole("button", { name: /^Port Locker/ }));
    await fireEvent.click(screen.getByRole("button", { name: "Sell Locker" }));
    expect(sell).toHaveBeenLastCalledWith(expect.objectContaining({ listingId: 134 }), 9, true, 77);
  });

  it("never offers the bid's whole quantity from an empty hold", async () => {
    open("trade", (frame) => {
      ((frame["ship"] as Json)["stowage"] as Json)["items"] = [];
    });
    expect(screen.getByRole("button", { name: "Sell 1" })).toBeTruthy();
    expect((screen.getByRole("button", { name: "Max sell quantity for metal concentrate" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Increase sell quantity for metal concentrate" }) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe("a bid whose buyer has not the money for all of it (B-493)", () => {
  it.each([
    [40, "wants 40 t"],
    [1, "wants 40 t, buys 1 t now"],
    [0, "wants 40 t · (unfunded)"],
  ])("with money for %i t reads %s", (available_qty, words) => {
    open("trade", (frame) => {
      const bid = (frame["listings"] as Json[])[0]!;
      Object.assign(bid, { available_qty, wanted_qty: 40, funded: available_qty > 0 });
    });
    const row = document.querySelector(".sellbtn")!.closest(".lrow")!;
    const text = row.querySelector(".lmeta > .muted")!.textContent!.trim();
    expect(text.slice(text.indexOf("wants"))).toBe(`${words} · Metals and ore, Exchange Hall`);
  });
});

describe("a sale from the hold of a ship that lies elsewhere (B-042)", () => {
  /** The server falls back to the helm's ship when none is docked at this port. */
  const away = (frame: Json): void => {
    (frame["ship"] as Json)["port"] = "stickney_port";
  };
  const vendor = { id: "#327", name: "Margit Sondergaard", bio: "Ore desk factor.", isNpc: true };

  it("is offered nowhere on the desk", async () => {
    const { app } = open("trade");
    expect(screen.getByLabelText("sell cargo payday").textContent).toContain("2 t metal concentrate");
    expect(within(screen.getByLabelText("your hold and credits")).getByRole("button", { name: /^Sell All/ })).toBeTruthy();
    app.tacsim.openNpcModal(vendor);
    flushSync();
    expect(screen.getByRole("button", { name: /^Sell 2 metal concentrate/ })).toBeTruthy();
    cleanup();

    const { app: other } = open("trade", away);
    expect(screen.queryByLabelText("sell cargo payday")).toBeNull();
    const hold = within(screen.getByLabelText("your hold and credits"));
    expect(hold.getByText("metal concentrate")).toBeTruthy();
    expect(hold.queryByRole("button", { name: /^Sell/ })).toBeNull();
    const button = screen.getByRole("button", { name: "No Ship Here" }) as HTMLButtonElement;
    expect(button.disabled).toBe(true);
    expect(button.title).toContain("Your ship is not docked at this port");
    expect((within(button.parentElement!).getByRole("button", { name: "All" }) as HTMLButtonElement).disabled).toBe(true);
    other.tacsim.openNpcModal(vendor);
    flushSync();
    expect(screen.queryByRole("button", { name: /^Sell/ })).toBeNull();
  });

  it("does not stop a sale from the locker into a player's own bid", async () => {
    const { sell } = open("trade", (frame) => {
      away(frame);
      (frame["listings"] as Json[])[0]!["is_personal"] = true;
    });
    await fireEvent.click(screen.getByRole("button", { name: "From Locker (#77)" }));
    await fireEvent.click(screen.getByRole("button", { name: "Max sell quantity for metal concentrate" }));
    await fireEvent.click(screen.getByRole("button", { name: "Sell 9 (Locker)" }));
    expect(sell).toHaveBeenLastCalledWith(expect.objectContaining({ listingId: 134 }), 9, false, 77);
  });
});

it("the locker desk moves loose goods and leaves parts and sealed lots (B-223)", async () => {
  const { onCmd } = open("inventory");
  await fireEvent.click(screen.getByRole("button", { name: /^Port Locker/ }));
  const deck = screen.getByLabelText("ship hold and port locker transfer");
  await fireEvent.click(within(deck).getByRole("button", { name: "All" }));
  const part = within(deck).getByRole("button", { name: "Store 0 →" }) as HTMLButtonElement;
  expect(part.disabled).toBe(true);
  expect(part.title).toContain("sealed lots");
  await fireEvent.click(within(deck).getByRole("button", { name: "Store 2 →" }));
  expect(onCmd).toHaveBeenLastCalledWith(expect.stringMatching(/^@inv\/move \d+\/metals:2=77$/));
  await fireEvent.click(within(deck).getByRole("button", { name: "← Load 9" }));
  expect(onCmd).toHaveBeenLastCalledWith(expect.stringMatching(/^@inv\/move 77\/metals:9=\d+$/));
});

it("a part sells one at a time, whatever button is pressed", () => {
  const app = new GameApp();
  const sent = vi.spyOn(app, "submit").mockReturnValue(undefined as never);
  const row = { listingId: 14, goodId: "tacsim.part.plant.light_mk1" } as never;
  app.tacsim.sellListing(row, 3, true);
  app.tacsim.sellListing(row, 3);
  const sales = sent.mock.calls.map(([line]) => line).filter((line) => line.startsWith("+market/sell"));
  expect(sales).toEqual(["+market/sell 14=1", "+market/sell 14=1"]);
});

it("the advisor loads the locker's goods for a port house with one press (B-042)", async () => {
  const { onCmd } = open("trade", (frame) => {
    ((frame["ship"] as Json)["stowage"] as Json)["items"] = [];
  });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
  const card = screen.getByLabelText("cargo portfolio liquidation advisor");
  expect(within(card).queryByRole("button", { name: /Sell/ })?.textContent?.trim()).toBe("Load ×9 to Sell");
  await fireEvent.click(within(card).getByRole("button", { name: "Load ×9 to Sell" }));
  expect(onCmd).toHaveBeenLastCalledWith(expect.stringMatching(/^@inv\/move 77\/metals:9=\d+$/));
});

it("a locker that the server cannot read is not shown as none (B-432)", async () => {
  const unread = (frame: Json): void => {
    frame["locker"] = null;
  };
  const { app } = open("inventory", unread);
  await fireEvent.click(screen.getByRole("button", { name: /^Port Locker/ }));
  const deck = screen.getByLabelText("ship hold and port locker transfer");
  expect(within(deck).getByRole("status").textContent).toBe(LOCKER_UNREAD);
  expect(deck.textContent).not.toMatch(/open a port locker/i);
  const advice = buildLockerEconomicsAdvisor(app.tacsim.trade);
  expect([advice.statusLabel, advice.advisoryNote, advice.openLockerCommand]).toEqual(["Not Known", LOCKER_UNREAD, null]);

  cleanup();
  open("trade", unread);
  await fireEvent.click(screen.getByRole("button", { name: "Post Bid" }));
  expect(screen.getByLabelText("buy bid destination vault").textContent).toContain(LOCKER_UNREAD);
});

it("the inventory says that a cost is unknown (B-040)", () => {
  open("inventory");
  expect(document.querySelector(".inv-paid-tag")?.textContent).toBe("Cost unknown");
  expect(document.querySelector(".pnl-pill")).toBeNull();
  expect(screen.getByLabelText("cargo portfolio valuation").textContent).toContain("Cost unknown for 2 of 2");
});

describe("the buy bid form", () => {
  const bidBox = async (): Promise<HTMLElement> => {
    await fireEvent.click(screen.getByRole("button", { name: "Post Bid" }));
    return screen.getByLabelText("post player buy bid composer");
  };

  it("takes a zero balance for no money (B-043)", async () => {
    open("trade", (frame) => {
      Object.assign(frame, { balance_minor: 0, balance_text: "0.00cr" });
    });
    const button = within(await bidBox()).getByRole("button", { name: "Insufficient Credits" }) as HTMLButtonElement;
    expect(button.disabled).toBe(true);
  });

  it("receives into the locker alone, and into nothing without one (B-096)", async () => {
    open("trade");
    let box = await bidBox();
    expect(box.textContent).not.toContain("Ship Hold");
    expect(box.textContent).toContain("into=77");
    cleanup();
    open("trade", (frame) => {
      frame["locker"] = { ...(frame["locker"] as Json), open: false, vault_id: null, items: [] };
    });
    box = await bidBox();
    expect(box.textContent).toContain("Open a port locker here first");
    expect((within(box).getByRole("button", { name: "Post Buy Bid" }) as HTMLButtonElement).disabled).toBe(true);
  });
});

it("a haul for an organization that is not one word is not posted as the player's own (B-061)", async () => {
  const { onCmd } = open("trade");
  await fireEvent.click(screen.getByRole("button", { name: "Jobs & Crew" }));
  onCmd.mockClear();
  const org = screen.getByLabelText("haul post as organization");
  await fireEvent.input(org, { target: { value: "Vesta Carrying" } });
  flushSync();
  const post = screen.getByRole("button", { name: /^Post Haul/ }) as HTMLButtonElement;
  expect(post.disabled).toBe(true);
  expect(screen.getByRole("alert").textContent).toContain("As org takes one word");
  await fireEvent.input(org, { target: { value: "org:vcc" } });
  flushSync();
  await fireEvent.click(post);
  expect(onCmd).not.toHaveBeenCalled();
  await fireEvent.click(post);
  expect(onCmd).toHaveBeenCalledWith(expect.stringMatching(/ as=org:vcc go$/));
});

describe("a price that only the server has (B-065, B-073, B-074, B-086)", () => {
  it("is not claimed by the works list, the value chains or the advisor cards", async () => {
    open("trade", (frame) => {
      const metals = (frame["listings"] as Json[])[0]!;
      const items = ((frame["ship"] as Json)["stowage"] as Json)["items"] as Json[];
      const held = (good: string, qty: number): Json => ({ ...items[0]!, good, label: good, qty, movable_qty: qty });
      ((frame["ship"] as Json)["stowage"] as Json)["items"] = [held("metal_ore", 20), held("structural_alloys", 5), held("industrial_parts", 5)];
      frame["listings"] = [metals, { ...metals, id: 135, side: "ask", good: "metal_ore", good_label: "metal ore", unit_price_minor: 3_000 }];
      frame["balance_minor"] = 900_000_000;
    });
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    expect(screen.getByLabelText("refining margin for metals").textContent).toMatch(/\+[\d,.]+ Cr before works fee/);
    expect(screen.getByLabelText("ore refining chains").textContent).toContain("before works fee");

    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    const margins = screen.getByLabelText("refining margin comparison");
    expect(margins.textContent).toContain("Quote Works Fee");
    await fireEvent.change(screen.getByLabelText("Procurement recipe"), { target: { value: "tv_escort" } });
    const plan = screen.getByLabelText("active bom procurement plan").textContent!;
    expect(plan).toContain("100% of Bulk Materials Stowed");
    expect(plan).toContain("without the hull's parts and the yard fee");
    expect(document.body.textContent).not.toMatch(/Smelt Profit|Craft Cheaper|Refine First|All materials stowed|value-add|\d+ profitable|Hull Affordable|Pair Funded/);
  });

  it("is not called local stock when nobody here sells the inputs (B-041)", async () => {
    open("trade");
    await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
    await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
    await fireEvent.change(screen.getByLabelText("Procurement recipe"), { target: { value: "fittings" } });
    const plan = screen.getByLabelText("active bom procurement plan").textContent!;
    expect(plan).toContain("None sold here, priced from the bulletin and the catalog");
    expect(plan).not.toContain("Partial local stock");
  });
});
