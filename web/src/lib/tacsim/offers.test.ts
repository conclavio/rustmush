// CL.10b (Q-53-6): the buttons near the chat come from `panel.offers`, and no line of the game makes one.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { RecordedServer, sample } from "../fixtures/recordedServer";
import { GATHER_MS } from "../stores/portFeeds.svelte";
import { actOf } from "./acts";
import { offerButton } from "./offers.svelte";
import { asRow, listOf, type Row } from "./worldFeeds";

type Case = { name: string; offer: Row; answer: Row | null; button: Row | null };
const TABLE = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/offer_buttons.json"), "utf8")) as { cases: Case[] };

const ROWS = listOf(sample("panel_offers.json")["offers"])!;
const row = (id: string): Row => ROWS.find((offer) => String(offer["id"]).startsWith(id))!;
const FARE = "accept_fare:#805.991.30000";

describe("the button of an offer", () => {
  it.each(TABLE.cases.map((one) => [one.name, one] as const))("%s", (_name, { offer, answer, button }) => {
    const made = offerButton(offer, answer);
    const { id, command } = offer;
    expect(made && { ...made, gate: undefined }).toEqual(
      button && { id, command, label: button["label"], names: button["names"], parts: button["parts"], twice: button["twice"], gate: undefined },
    );
    if (made) expect([made.gate.disabled, made.gate.reason]).toEqual([button!["disabled"], button!["reason"]]);
  });

  it("each spending offer is on the list of the acts, so its line asks twice from every button", () => {
    const all = [...ROWS, ...TABLE.cases.map(({ offer }) => offer)];
    const spending = all.filter((offer) => offer["act"] === "spending" && offer["verb"] !== "accept_fare");
    expect(new Set(spending.map((offer) => offer["verb"]))).toEqual(new Set(["accept_quote", "hire_crew", "buy_core"]));
    for (const offer of spending) expect(actOf(String(offer["command"])), String(offer["id"])).not.toBeNull();
  });
});

describe("the offers of a player", () => {
  let server: RecordedServer;
  let close = (): void => {};
  beforeEach(() => {
    vi.useFakeTimers();
    server = new RecordedServer();
    server.frames["port.jobs"] = sample("port_jobs_crew.json");
  });
  afterEach(() => {
    close();
    vi.useRealTimers();
  });

  const offers = (...rows: Row[]): void => {
    const data = { ...sample("panel_offers.json"), offers: { rows, total: rows.length, truncated: false } };
    server.deliver("panel", { feed: "panel.offers", kind: "keyframe", data });
    // The scene screen shows what the list points at.
    close();
    close = server.app.portFeeds.showAll(server.app.offers.shown);
  };
  const answered = (): unknown => vi.advanceTimersByTime(GATHER_MS + server.latencyMs);
  const labels = (): string[] => server.app.offers.buttons.map(({ label }) => label);

  it("draws the server's own list, with its commands as they are", () => {
    offers(...ROWS);
    server.deliver("panel", {
      feed: "tacsim.quests",
      kind: "keyframe",
      data: { available: [{ ...asRow(asRow(row("accept_quest")["row"])["match"]), title: "Ma's Connections", giver_name: "Ma Okafor" }] },
    });
    answered();
    // Order 1 and #802 are in no row of these samples: the player has hired her.
    expect(server.app.offers.buttons.map(({ label, twice }) => [label, twice])).toEqual([
      ["Accept Passage: Nadia Okafor-Sato (300.00cr)", false],
      ["Accept Quest: Ma's Connections", false],
      ["Hire Rook Adeyemi (10.00cr an IC day)", true],
      ["Hire Sana Okonkwo (20.00cr an IC day)", true],
      ["Take Survey ahuna-a (500.00cr)", true],
    ]);
    for (const { id, command } of server.app.offers.buttons) expect(command).toBe(row(id)["command"]);
    expect(server.asked.filter(({ feed }) => feed === "port.jobs").map(({ params }) => params)).toEqual([
      { sections: ["crew_for_hire"] },
      { kind: "survey", venue: "ceres", sections: ["board"] },
    ]);
    expect(server.commands).toEqual([]);
  });

  it("a list that comes before its rows waits for them", () => {
    offers(row("hire_crew:#803"));
    expect(labels()).toEqual([]);
    answered();
    expect(labels()).toEqual(["Hire Rook Adeyemi (10.00cr an IC day)"]);
  });

  it("asks for the rows again with each new list", () => {
    offers(row("hire_crew:#803"));
    answered();
    offers(row("hire_crew:#804"), row("hire_crew:#803"));
    answered();
    expect(server.asked.filter(({ feed }) => feed === "port.jobs")).toHaveLength(2);
  });

  it("an offer that is gone from the list is gone, and so is its first press", () => {
    offers(row("hire_crew:#803"), row("accept_fare"));
    answered();
    const [hire] = server.app.offers.buttons;
    server.app.takeOffer(hire!);
    expect(server.app.twice.waiting?.names).toBe("Hire Rook Adeyemi for 10.00cr an IC day");
    offers(row("accept_fare"));
    expect(labels()).toEqual(["Accept Passage: Nadia Okafor-Sato (300.00cr)"]);
    expect(server.app.twice.waiting).toBeNull();
    expect(server.commands).toEqual([]);
  });

  it("a spending offer goes out on the second press, and a plain one on the first", () => {
    offers(row("hire_crew:#803"), row("accept_fare"));
    answered();
    const [hire, fare] = server.app.offers.buttons;
    const press = (offer: typeof hire & object): void => server.app.takeOffer(offer);
    press(hire!);
    expect(server.commands).toEqual([]);
    press(hire!);
    press(fare!);
    expect(server.commands).toEqual([row("hire_crew:#803")["command"], row("accept_fare")["command"]]);
  });

  it("one that was dismissed stays away until its id changes", () => {
    const fare = row("accept_fare");
    offers(fare);
    server.app.offers.dismiss();
    expect(labels()).toEqual([]);
    offers();
    offers(fare);
    expect(labels()).toEqual([]);
    const next = { ...fare, id: "accept_fare:#805.1200.35000", terms: { ...asRow(fare["terms"]), fare_minor: 35_000, fare_text: "350.00cr" } };
    offers(next);
    expect(labels()).toEqual(["Accept Passage: Nadia Okafor-Sato (350.00cr)"]);
  });

  it("a reconnect waits for the first frame, and still knows what was dismissed", () => {
    offers(row("accept_fare"));
    server.login("#7");
    expect(labels()).toEqual([]);
    offers(row("accept_fare"));
    expect(labels()).toHaveLength(1);
    server.app.offers.dismiss();
    server.login("#7");
    offers(row("accept_fare"));
    expect(labels()).toEqual([]);
  });

  it("another character sees nothing of the last one, and has dismissed nothing", () => {
    offers(row("accept_fare"));
    server.app.offers.dismiss();
    offers(row("accept_fare"), row("hire_crew:#803"));
    answered();
    server.deliver("session_info", { character: { id: "#8", name: "Ben", kind: "player" }, account: "ann", connections: 1 });
    expect(labels()).toEqual([]);
    offers(row("accept_fare"));
    expect(server.app.offers.buttons.map(({ id }) => id)).toEqual([FARE]);
  });

  it("the first list of a login can come before the server says who plays", () => {
    server.deliver("hello", { proto: 1, server: "test", features: [], panels: [] });
    offers(row("accept_fare"), row("hire_crew:#803"));
    server.deliver("session_info", { character: { id: "#8", name: "Ben", kind: "player" }, account: "ann", connections: 1 });
    answered();
    expect(labels()).toHaveLength(2);
  });

  it("another price behind the same command is another offer: the first press is over, and the old row gives no button", () => {
    const core = TABLE.cases.find(({ offer }) => offer["verb"] === "buy_core")!;
    const priced = (minor: number): Row => ({ ...core.offer, id: `buy_core:#902.991.${minor}` });
    const reads = (minor: number, text: string): void => {
      const answer = structuredClone(core.answer)!;
      for (const its of listOf(asRow(answer["core_shop"])["offers"])!) Object.assign(its, { price_minor: minor, price_text: text });
      server.frames["port.industry"] = { ...sample("port_industry.json"), ...answer };
    };
    const { app } = server;
    reads(9_000, "90.00cr");
    offers(priced(9_000));
    answered();
    app.takeOffer(app.offers.buttons[0]!);
    expect(app.twice.waiting?.names).toContain("for 90.00cr");

    reads(900_000, "9,000.00cr");
    offers(priced(900_000));
    expect(app.twice.waiting).toBeNull();
    expect(labels()).toEqual([]);
    offers(priced(900_000));
    expect(labels()).toEqual([]);
    answered();
    app.takeOffer(app.offers.buttons[0]!);
    expect(app.twice.waiting?.names).toContain("for 9,000.00cr");
    // Other words under the same id end the first press too, and so does a new login.
    reads(800_000, "8,000.00cr");
    server.change("port.industry/core_shop");
    answered();
    expect(app.twice.waiting).toBeNull();
    app.takeOffer(app.offers.buttons[0]!);
    server.login("#7");
    expect(app.twice.waiting).toBeNull();
    expect(server.commands).toEqual([]);
  });

  it("a server too old for the feed, or a newer version of it, gives no button and no error", () => {
    answered();
    expect(labels()).toEqual([]);
    const data = { ...sample("panel_offers.json"), schema: { id: "panel.offers", version: 2, retain: "latest" } };
    server.deliver("panel", { feed: "panel.offers", kind: "keyframe", data });
    expect(labels()).toEqual([]);
    server.deliver("panel", { feed: "panel.offers", kind: "keyframe", data: null });
    expect(labels()).toEqual([]);
  });

  it("no line of the game makes a button, whoever wrote it, and each is shown whole", () => {
    const token = "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99";
    const actor = { id: "#801", name: "Leila" };
    server.deliver("room", { id: "#10", name: "Hall", desc: [], contents: [actor], exits: [], ambient: { occupants: { npcs: ["#801"], players: [] } } });
    for (const kind of ["say", "emit", "page"]) server.deliver("narrative", { kind, actor, text: [{ text: token }] });
    for (const tag of ["offer", "player_text", "system"]) server.deliver("sys", [{ text: token, tag }]);
    expect(labels()).toEqual([]);
    expect(server.app.scrollback.entries.filter((entry) => JSON.stringify(entry).includes(token))).toHaveLength(6);
  });

  it("shows the answer to a command whose desk is gone (Q-53-35, CL.55a)", () => {
    const { app } = server;
    app.tacsim.activeModal = "trade";
    for (const [command, answer] of [
      ["@formation/list", "No formations exist."],
      ["@op/list", "No operations are declared."],
      ["+market/sell #412=#88", "Offered. Contract #551 already holds the vendor's payment. Accept it (@contract/accept #551)."],
    ] as const) {
      app.submit(command);
      expect(JSON.stringify(app.scrollback.entries.at(-1))).toContain(`> ${command}`);
      server.deliver("sys", [{ text: answer, tag: "system" }]);
      expect(JSON.stringify(app.scrollback.entries.at(-1))).toContain(answer.slice(0, 40));
    }
  });
});
