// @vitest-environment jsdom
// The shops of a port in the trade window, the talk window and the quest box (plan PT12), against the recorded server.

import { render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { PORTS } from "$lib/tacsim/reference";
import { BOARD_READS, type PortTradeSnapshot } from "$lib/tacsim/trade";
import QuestDialogModal from "./QuestDialogModal.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";

type Json = Record<string, unknown>;

const EXCHANGE = "room.c07_exchange";
const CHANDLERY = "room.c08_chandlery";
const DOCKMASTER = "room.c14_dockmaster";
const KEEPERS = { metals: "#327", ice: "#326", stores: "#317", arms: "#330" };

/** In the hold, with the bid of the port that the server names for them. */
const FITTINGS = {
  good: "industrial_parts", label: "yard fittings, crated", qty: 3,
  bid_here: { listing: 18, qty: 3, unit_price_minor: 60_000, price_text: "600.00cr", can_sell: true },
};

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => vi.useRealTimers());

const frame = () => server.frames["port.trade"]!;
const pass = async (times = 3) => {
  for (let i = 0; i < times; i += 1) {
    await tick();
    vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
    await tick();
  }
};
const text = () => document.body.textContent!.replace(/\s+/g, " ");
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const press = async (name: string | RegExp) => {
  button(name).click();
  await pass(1);
};
const title = () => document.querySelector(".mhead h2")!.textContent;
/** The asks and the bids that the window shows, by their goods. */
const rows = () => {
  const { asks, bids } = server.app.tacsim.trade;
  const [buy, sell] = [...document.querySelectorAll(".tcol")];
  const shown = (side: Element, all: readonly { listingId: number; goodId: string }[]) =>
    [...side.querySelectorAll(".lrow .lmeta")].map((row) => {
      const id = Number(/#(\d+) ·/.exec(row.textContent!)![1]);
      return all.find((it) => it.listingId === id)!.goodId;
    });
  return { asks: shown(buy!, asks), bids: shown(sell!, bids) };
};

function show() {
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  return pass();
}
/** Opens the trade window in a room, as `openModal` takes it: a shop, null for the whole port, or nothing. */
function open(room: string, ...shop: [] | [string | null]) {
  server.app.tacsim.serverStationRoomEntry = room;
  server.app.tacsim.openModal("trade", ...shop);
  return show();
}
function applyQuest(commodity: string, kind: string, room_entry: string, giver = "#327") {
  const step = {
    id: "s", title: `Trade 60 ${commodity}`, instructions: "", room_entry, room_name: "", checked: false, live_ready: false,
    objective: { kind, mode: "", commodity, quantity: 60 },
  };
  server.app.quests.applyFrame({ active: [{ key: "q", title: "A quest", giver_id: giver, turn_in_id: giver, checkpoints: [step] }] });
}

it("shows the rows of the open shop alone, and in the whole port where each row is", async () => {
  await open(DOCKMASTER, "ice");
  expect(title()).toBe("ICE AND FUEL (ROSALIND QURESHI-MBEKI)");
  expect(rows()).toEqual({ asks: ["propellant", "volatiles"], bids: [] });
  expect(text()).toContain("Ice and fuel buys nothing here now.");
  expect(screen.queryByRole("button", { name: /^Spreads/ })).toBeNull();

  await press("Whole Port");
  expect(title()).toBe("CERES FREEPORT");
  expect(rows().asks).toHaveLength(10);
  expect(text()).toContain("· Ship's stores, Co-op Chandlery");
  expect(button(/^Spreads/)).toBeTruthy();
  await press("Shop: Ice and fuel");
  expect(rows().asks).toEqual(["propellant", "volatiles"]);
  expect(text()).not.toContain("· Ship's stores, Co-op Chandlery");
});

it("has one line in the whole port for the minerals that are not aboard, and its button opens their shop", async () => {
  const [sample] = frame()["listings"] as Json[];
  const bid = (id: number, good: string, shop: string) => ({ ...sample, id, side: "bid", good, good_label: good, shop });
  frame()["listings"] = [
    bid(9, "metal_ore", "metals"),
    bid(8, "rust_cake_ore", "assay"),
    bid(7, "star_iron_ore", "assay"),
    bid(6, "smelling_salt_ore", "assay"),
  ];
  frame()["next_after"] = null;
  const line = () => screen.queryByLabelText("bids of Minerals and finds")?.textContent!.replace(/\s+/g, " ").trim();
  await open(EXCHANGE, null);
  expect(rows().bids).toEqual(["metal_ore"]);
  expect(line()).toBe("Minerals and finds: 3 bids at the Registry & Co-op Desk Open Minerals and finds");
  // What the filter hides of the rest is not counted, and no filter says that the folded bids are hidden.
  await press("In Hold");
  expect(line()).toBeUndefined();
  expect(text()).toContain("1 bid to sell to is hidden.");
  await press("All");
  await press("Open Minerals and finds");
  expect(title()).toBe("MINERALS AND FINDS (MATTHIAS KALU)");
  expect(rows().bids).toEqual(["rust_cake_ore", "star_iron_ore", "smelling_salt_ore"]);
  expect(line()).toBeUndefined();

  const [item] = ((frame()["ship"] as Json)["stowage"] as Json)["items"] as Json[];
  Object.assign(item!, { good: "smelling_salt_ore", label: "smelling salt", unit: "case", qty: 5 });
  server.change("port.trade/ship");
  await pass();
  expect(rows().bids).toEqual(["smelling_salt_ore", "rust_cake_ore", "star_iron_ore"]);
  await press("Whole Port");
  expect(rows().bids).toEqual(["smelling_salt_ore", "metal_ore"]);
  expect(line()).toContain("Minerals and finds: 2 more bids at the Registry & Co-op Desk");
});

it("opens on the shop of the quest's good, else on the one whose room this is, else on the whole port", async () => {
  const opened = async (room: string) => {
    server.app.tacsim.closeModal();
    await tick();
    server.app.tacsim.serverStationRoomEntry = room;
    server.app.tacsim.openModal("trade");
    await pass();
    return title();
  };
  await show();
  expect(await opened(EXCHANGE)).toBe("CERES FREEPORT");
  expect(await opened(CHANDLERY)).toBe("SHIP'S STORES (DOV AKINTOLA)");
  expect(await opened(DOCKMASTER)).toBe("ARMS AND PARTS (INES ZABALA-QUINN)");
  applyQuest("propellant", "market_purchase", EXCHANGE);
  expect(await opened(DOCKMASTER)).toBe("ICE AND FUEL (ROSALIND QURESHI-MBEKI)");
  // The palette names no shop, and opens the whole port.
  applyQuest("propellant", "market_purchase", EXCHANGE);
  server.app.tacsim.closeModal();
  await tick();
  server.app.tacsim.openModal("trade", null);
  await pass();
  expect(title()).toBe("CERES FREEPORT");
  // A quest that sells at another port does not mean the bid of this one.
  applyQuest("industrial_parts", "trade", "room.p07_receiving");
  expect(await opened(DOCKMASTER)).toBe("ARMS AND PARTS (INES ZABALA-QUINN)");
});

it("names the shop of the quest's good, and opens it at once", async () => {
  applyQuest("propellant", "market_purchase", EXCHANGE);
  await open(DOCKMASTER, "arms");
  expect(text()).toContain("Your quest's reaction mass is at Ice and fuel, Exchange Hall.");
  await press("Open Ice and fuel");
  expect(title()).toBe("ICE AND FUEL (ROSALIND QURESHI-MBEKI)");
  expect(text()).not.toContain("Your quest's reaction mass is at");
});

it("keeps the strip that sells the hold in every shop", async () => {
  const stowage = (frame()["ship"] as Json)["stowage"] as Json;
  const [item] = stowage["items"] as Json[];
  Object.assign(item!, { ...FITTINGS });
  await open(DOCKMASTER, "arms");
  const strip = within(screen.getByLabelText("sell cargo payday"));
  expect(strip.getByRole("button", { name: /^Sell 3/ })).toBeTruthy();
});

it("reads on while only other shops have rows, and says until then that it reads", async () => {
  const [row] = frame()["listings"] as Json[];
  const rowsOf = (from: number, count: number, shop: string) =>
    Array.from({ length: count }, (_, i) => ({ ...row, id: from - i, good: shop === "arms" ? "ammo_he_105" : "provisions", shop }));
  frame()["listings"] = rowsOf(1_000, 20, "arms");
  frame()["next_after"] = 981;
  server.behind = [...rowsOf(980, BOARD_READS, "arms"), ...rowsOf(5, 1, "stores")];
  await open(EXCHANGE, "stores");
  expect(text()).toContain("Reading the board...");
  expect(text()).not.toContain("sells nothing here now");
  await pass(8);
  expect(rows().asks).toEqual(["provisions"]);
  expect(text()).toContain("Ship's stores buys nothing here now.");
});

it("shows the whole port to a player on an older server", async () => {
  delete frame()["shops"];
  for (const row of frame()["listings"] as Json[]) delete row["shop"];
  await open(DOCKMASTER, "arms");
  expect(title()).toBe("CERES FREEPORT");
  expect(rows().asks).toHaveLength(10);
  expect(screen.queryByRole("button", { name: "Whole Port" })).toBeNull();
});

it("offers in the talk window only what the keeper's own shop trades", async () => {
  // Rows of the second page: the ores that Margit buys.
  const [metals] = ((frame()["ship"] as Json)["stowage"] as Json)["items"] as Json[];
  Object.assign(metals!, { ...FITTINGS });
  const talk = async (shop: keyof typeof KEEPERS) => {
    server.app.tacsim.closeModal();
    await tick();
    server.app.tacsim.openNpcModal({ id: KEEPERS[shop], name: "Somebody", bio: "", isNpc: true });
    await pass();
  };
  const offers = () => screen.queryAllByRole("button", { name: /^(\[Q\] )?(Buy|Sell|Top Up) / }).map((it) => it.textContent!.trim());
  applyQuest("propellant", "market_purchase", EXCHANGE);
  await show();
  await talk("stores");
  // Dov buys the fittings. The fuel of the quest is Rosalind's.
  expect(offers().some((it) => it.includes("yard fittings"))).toBe(true);
  expect(offers().join()).not.toMatch(/fuel|reaction mass/i);
  expect(text()).toContain("Your quest's reaction mass is at Ice and fuel, Exchange Hall.");
  await talk("metals");
  expect(offers().join()).not.toMatch(/fuel|reaction mass|yard fittings/i);
  await talk("ice");
  expect(offers().join()).toMatch(/fuel|reaction mass/i);
  expect(text()).not.toContain("Your quest's reaction mass is at");
  server.app.tacsim.closeModal();
  await tick();
  server.app.tacsim.openNpcModal({ id: KEEPERS.arms, name: "Ines Zabala-Quinn", bio: "", isNpc: true });
  await pass();
  await press("Which rounds fit my rig?");
  expect(server.commands.at(-1)).toBe("say Ines Zabala-Quinn, which rounds fit my rig?");
  await press("Open shop: Arms and parts");
  await pass();
  expect(title()).toBe("ARMS AND PARTS (INES ZABALA-QUINN)");
  await talk("ice");
  await press("Open shop: Ice and fuel");
  await pass();
  expect(title()).toBe("ICE AND FUEL (ROSALIND QURESHI-MBEKI)");
});

it("has the keeper's shops in their quest box, first the one with the quest's good", async () => {
  const [arms] = (frame()["shops"] as Json[]).filter(({ id }) => id === "arms");
  arms!["keeper_id"] = KEEPERS.metals;
  applyQuest("ammo_he_105", "market_purchase", DOCKMASTER);
  server.app.quests.openNpcDialog(KEEPERS.metals);
  render(QuestDialogModal, { props: { app: server.app, onCmd: () => {} } });
  await pass();
  const names = screen.getAllByRole("button", { name: /^Open shop: / }).map((it) => it.textContent);
  expect(names).toEqual(["Open shop: Arms and parts", "Open shop: Metals and ore"]);
  await press("Open shop: Metals and ore");
  expect(server.app.quests.dialogOpen).toBe(false);
  expect(server.app.tacsim.activeModal).toBe("trade");
  expect(server.app.tacsim.wantsShop).toBe("metals");
});

it("has a row in every shop of every port", async () => {
  const [sample] = frame()["listings"] as Json[];
  let id = 1_000;
  await show();
  for (const [venue, { shops, asks, bids, name }] of Object.entries(PORTS)) {
    const shopOf = (good: string) =>
      shops.find((shop) => shop.goods.includes(good) || (shop.parts && good.startsWith("tacsim.part.")))?.id ?? null;
    const listing = (side: string, good: string) => ({ ...sample, id: (id -= 1), side, good, shop: shopOf(good) });
    frame()["listings"] = [...Object.keys(asks).map((good) => listing("ask", good)), ...bids.map(({ good }) => listing("bid", good))];
    Object.assign(frame(), { venue, port_name: name, next_after: null });
    frame()["shops"] = shops.map((shop) => ({ id: shop.id, name: shop.name, keeper_id: null, keeper_name: null, rooms: [] }));
    server.change("port.trade/listings");
    for (const shop of shops) {
      server.app.tacsim.openModal("trade", shop.id);
      await pass();
      expect(title()).toBe(shop.name.toUpperCase());
      const { asks, bids } = rows();
      expect(asks.length + bids.length, `${venue} ${shop.id}`).toBeGreaterThan(0);
      server.app.tacsim.closeModal();
      await tick();
    }
  }
});

it("opens the shop of the good that the history leads to", async () => {
  await open(DOCKMASTER, "stores");
  await press("24-Week History");
  await pass();
  await press(/^(Buy on|View) Exchange$/);
  expect(title()).toBe("ICE AND FUEL (ROSALIND QURESHI-MBEKI)");
  expect(rows().asks).toEqual(["volatiles"]);
});

it("keeps the whole board for what is not about one shop", async () => {
  await open(DOCKMASTER, "arms");
  const { asks, bids }: PortTradeSnapshot = server.app.tacsim.trade;
  expect(asks.length + bids.length).toBe(20);
});
