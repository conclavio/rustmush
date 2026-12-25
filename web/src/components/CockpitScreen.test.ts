// @vitest-environment jsdom
//
// CockpitScreen mounted (16b cut B.2, `T-44`): the first component this suite
// renders into a DOM. The rest of the suite stays in node — this file alone
// opts into jsdom on its first line — because the stores and the controller
// need none, and a DOM for all of them would only hide which tests need one.
//
// **The rig**, for any later mount of this screen (16b cut B.3's seated-gate
// test reuses it): the app is a `CockpitStore` and a `focusComposer` spy and
// nothing else, which is also the whole of what the screen may reach for (the
// whitelist probe in `game.test.ts`); jsdom has no 2D canvas, so
// `HTMLCanvasElement.prototype.getContext` answers a RECORDING context of that
// canvas's own — the screen's and the offscreen terrain cache's apart — and
// every call lands in ONE log, in call order, with the canvas it was drawn on
// and the fill and stroke styles it was made under. The frame and the map are
// the committed fixtures every renderer reads (`fixtures/cockpit/`), so the
// geometry below is the fixture's: a 96 by 64 ground, `@` RA at (6,4), `x BA`
// at (36,14) and locked, `+ RB` at (2,9), `? X3` at (14,7), `? X4` at (50,33) —
// and (16b cut V.1) the named spots `A` The Ford at (25,3), `B` The Roof at
// (14,7) under X3, and `C` The Woods at (50,25).

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import CockpitScreen from "./CockpitScreen.svelte";
import { onlyReaches } from "./reach";
import { NOT_IN_A_COCKPIT } from "$lib/cockpit";
import type { GameApp } from "$lib/game.svelte";
import { CockpitStore } from "$lib/stores/cockpit.svelte";
import { PictureStore } from "$lib/stores/picture.svelte";

const DIR = "src/lib/fixtures/cockpit";

function json(name: string): Record<string, unknown> {
  return JSON.parse(readFileSync(resolve(process.cwd(), DIR, name), "utf8")) as Record<
    string,
    unknown
  >;
}

/** One logged call on a recording context. */
interface Call {
  op: string;
  args: unknown[];
  /** The canvas whose context took the call. */
  canvas: HTMLCanvasElement;
  fillStyle: string;
  strokeStyle: string;
}

/** The recording rig: one 2D context per canvas, made on its first
 * `getContext`, and one shared `log` in call order. */
function recordingRig(): {
  contextFor: (canvas: HTMLCanvasElement) => Record<string, unknown>;
  log: Call[];
} {
  const log: Call[] = [];
  const contexts = new Map<HTMLCanvasElement, Record<string, unknown>>();
  return {
    log,
    contextFor: (canvas) => {
      let ctx = contexts.get(canvas);
      if (ctx === undefined) {
        ctx = recordingContext(canvas, log);
        contexts.set(canvas, ctx);
      }
      return ctx;
    },
  };
}

/** A recording 2D context for `canvas`: every drawing call as a `vi.fn`, the
 * style properties settable, and each call appended to `log` with its canvas
 * and the styles it was made under — so a colour is asserted where it was
 * USED, not where it was set, and a call is asserted on the canvas it hit. */
function recordingContext(canvas: HTMLCanvasElement, log: Call[]): Record<string, unknown> {
  const ctx: Record<string, unknown> = {
    fillStyle: "",
    strokeStyle: "",
    font: "",
    lineWidth: 1,
    textBaseline: "alphabetic",
  };
  for (const op of [
    "fillRect",
    "fillText",
    "strokeText",
    "arc",
    "beginPath",
    "fill",
    "stroke",
    "moveTo",
    "lineTo",
    "closePath",
    "clearRect",
    "drawImage",
    // 16b cut V.1: a spot's hollow square.
    "strokeRect",
  ]) {
    ctx[op] = vi.fn((...args: unknown[]) => {
      log.push({
        op,
        args,
        canvas,
        fillStyle: String(ctx.fillStyle),
        strokeStyle: String(ctx.strokeStyle),
      });
    });
  }
  return ctx;
}

let fake: ReturnType<typeof recordingRig>;
let original: typeof HTMLCanvasElement.prototype.getContext;

beforeEach(() => {
  fake = recordingRig();
  original = HTMLCanvasElement.prototype.getContext;
  HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement) {
    return fake.contextFor(this);
  } as unknown as typeof HTMLCanvasElement.prototype.getContext;
});

afterEach(() => {
  HTMLCanvasElement.prototype.getContext = original;
});

/** **What the screen may touch on the app** (16b cut B.2), its picture
 * included: the payload it was handed, the box it prefills, the helm its keys
 * order through, the mind readout's two members, and the picture's own store
 * and the sky chart it draws space behind.
 * A WHITELIST and not a list of forbidden names on purpose: a blocklist passes
 * for every member it forgets, and `GameApp` grows. Every mount below enforces
 * it ({@link onlyReaches}); nothing here sends (`submit`, `runBinding`,
 * `client`, `act`), and the orders are prefills. */
const COCKPIT_REACH = [
  "cockpit",
  "focusComposer",
  "helm",
  "mindReadoutOpen",
  "refreshMindTrace",
  "picture",
  // The picture's space views read the sky chart's frame (see PictureView.test.ts).
  "chart",
] as const;

/** Mount the screen on a bare cockpit store; nothing fed yet. Doc 21 cut
 * G.3c: the picture above the map reaches for its own store and one spy,
 * `helm` (its keys' orders). */
function mount(): {
  app: GameApp;
  cockpit: CockpitStore;
  focusComposer: ReturnType<typeof vi.fn>;
  unmount: () => void;
} {
  const cockpit = new CockpitStore();
  const focusComposer = vi.fn();
  const picture = new PictureStore();
  const { app } = onlyReaches(
    { cockpit, focusComposer, picture, helm: vi.fn() } as unknown as GameApp,
    COCKPIT_REACH,
  );
  const { unmount } = render(CockpitScreen, { props: { app } });
  return { app, cockpit, focusComposer, unmount };
}

/** Mount and feed the fixture frame and its ground. */
async function seated(): Promise<ReturnType<typeof mount>> {
  const m = mount();
  m.cockpit.applyFrame(json("cockpit_frame.json"));
  m.cockpit.applyMap(json("arena_map.json"));
  await tick();
  return m;
}

/** The logged calls of one kind. */
function calls(op: string): Call[] {
  return fake.log.filter((c) => c.op === op);
}

/** Forget what has been drawn so far, so the next assertion counts one paint. */
function resetLog(): void {
  fake.log.length = 0;
}

/** The first argument of every `fillText`/`strokeText`: the labels painted. */
function texts(op: "fillText" | "strokeText"): unknown[] {
  return calls(op).map((c) => c.args[0]);
}

/** A one-slot detachment block as the server projects it (`detachment/live.rs`), with the
 * leader's standing order in the words of `directive_words`, or none. */
function detachmentWithOrder(objective: string | null): Record<string, unknown> {
  return {
    id: "7", revision: "8", term: "9", leader_slot: 1,
    slots: [
      { slot: 1, callsign: "RA", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:7:8:9 1 " },
    ],
    all_order_prefill: "ORDER DT:7:8:9 ALL ",
    my_order:
      objective === null ? null : { sequence: "10", from: "Aster", objective, response: null },
    wilco_command: objective === null ? null : "WILCO DT:7:8 10",
    negative_command: objective === null ? null : "NEGATIVE DT:7:8 10",
  };
}

function zoomButton(label: "zoom in" | "zoom out"): HTMLElement {
  return screen.getByRole("button", { name: label });
}

describe("CockpitScreen mounted", () => {
  it("shows numbered detachment orders, prefills order slots, and sends acknowledgements", async () => {
    const { cockpit, focusComposer, app } = await seated();
    cockpit.applyFrame({ ...json("cockpit_frame.json"), detachment: {
      id: "7", revision: "8", term: "9", leader_slot: 2,
      slots: [
        { slot: 1, callsign: "RA", pilot: null, controller: "automated", order_prefill: "ORDER DT:7:8:9 1 " },
        { slot: 2, callsign: "RB", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:7:8:9 2 " },
      ], all_order_prefill: "ORDER DT:7:8:9 ALL ",
      my_order: { sequence: "10", from: "Aster", objective: "hold", response: null },
      wilco_command: "WILCO DT:7:8 10", negative_command: "NEGATIVE DT:7:8 10",
    } });
    await tick();
    expect(screen.getByText("Leader: slot 2")).toBeTruthy();
    expect(screen.getByText("Order from Aster: hold")).toBeTruthy();
    expect(screen.getByText("Response: not acknowledged")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Order 1" }));
    expect(focusComposer).toHaveBeenLastCalledWith("ORDER DT:7:8:9 1 ");
    await fireEvent.click(screen.getByRole("button", { name: "Order ALL" }));
    expect(focusComposer).toHaveBeenLastCalledWith("ORDER DT:7:8:9 ALL ");
    await fireEvent.click(screen.getByRole("button", { name: "WILCO" }));
    expect(app.helm).toHaveBeenLastCalledWith("WILCO DT:7:8 10");
    await fireEvent.click(screen.getByRole("button", { name: "NEGATIVE" }));
    expect(app.helm).toHaveBeenLastCalledWith("NEGATIVE DT:7:8 10");
  });

  it("reads `Not in a cockpit.` before any frame", () => {
    mount();
    expect(screen.getByText(NOT_IN_A_COCKPIT)).toBeTruthy();
    expect(document.querySelector("canvas")).toBeNull();
  });

  it("shows the five panes and the legend once seated", async () => {
    await seated();
    const headings = [...document.querySelectorAll("h4")].map((h) => h.textContent);
    expect(headings).toEqual(["contacts", "status", "damage", "weapons", "notices"]);
    expect(document.querySelector(".legendline")?.textContent).toBe(
      "x BA  + RB  ? X3  ? X4  A The Ford  C The Woods",
    );
    expect(screen.queryByText(NOT_IN_A_COCKPIT)).toBeNull();
  });

  it("locks a contact on click and sends `SCAN` from the scan button", async () => {
    const { app } = await seated();
    const desigs = [...document.querySelectorAll("button.desig")];
    expect(desigs.map((b) => b.textContent)).toEqual(["BA", "RB", "X3", "X4"]);
    await fireEvent.click(desigs[0]!);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK BA");
    const scans = [...document.querySelectorAll("button.scanbtn")];
    expect(scans).toHaveLength(4);
    await fireEvent.click(scans[0]!);
    expect(app.helm).toHaveBeenLastCalledWith("SCAN BA");
  });

  it("locks `<designator>` when a contact marker is clicked on the arena window canvas", async () => {
    const { app, cockpit } = await seated();
    const canvas = document.querySelector("canvas")!;
    // At 5 px a cell on the 96x64 window, BA at (36, 14) sits at (182.5, 247.5).
    await fireEvent.click(canvas, { clientX: 182, clientY: 247 });
    expect(app.helm).toHaveBeenLastCalledWith("LOCK BA");
    // Clicking `@` at (6, 4) -> (32.5, 297.5) or spot `A` at (25, 3) -> (127.5, 302.5)
    // does not lock self or surveyed ground.
    await fireEvent.click(canvas, { clientX: 32, clientY: 297 });
    await fireEvent.click(canvas, { clientX: 127, clientY: 302 });
    expect(app.helm).toHaveBeenCalledTimes(1);
    // Mars surface map uses the Mars biome palette on the offscreen terrain cache.
    resetLog();
    cockpit.applyMap({ ...json("arena_map.json"), surface: "proving_ground_mars" });
    await tick();
    expect(calls("fillRect")[0]?.fillStyle).toBe("#b05634");
  });

  it("bands BA's chips from its reading", async () => {
    await seated();
    // BA is the one contact with a close look on it (`ggyrd` over the one table).
    const chips = [...document.querySelectorAll(".chips")];
    expect(chips).toHaveLength(1);
    const bands = [...chips[0]!.querySelectorAll(".chip")].map((c) => [
      c.textContent,
      c.getAttribute("data-band"),
    ]);
    expect(bands).toEqual([
      ["engine", "green"],
      ["hull", "green"],
      // A word that is not green carries its band letter, as the TUI's row does.
      ["left_track/y", "yellow"],
      ["right_track/r", "red"],
      ["turret/d", "destroyed"],
    ]);
  });

  it("zooms in with `+` and out with `−`, and the readout follows", async () => {
    await seated();
    const zin = zoomButton("zoom in");
    const zout = zoomButton("zoom out");
    expect(zin.textContent).toBe("+");
    expect(zout.textContent).toBe("−");
    expect(screen.getByText("128 cells")).toBeTruthy();
    await fireEvent.click(zin);
    expect(screen.getByText("64 cells")).toBeTruthy();
    await fireEvent.click(zout); // back to 128
    await fireEvent.click(zout);
    expect(screen.getByText("256 cells")).toBeTruthy();
  });

  it("draws on a canvas named for the screen reader", async () => {
    await seated();
    const canvas = document.querySelector("canvas");
    expect(canvas?.getAttribute("aria-label")).toBe("arena window");
    // The whole 96 by 64 ground at 5 px a cell (`floor(560 / 96)`).
    expect(canvas?.width).toBe(96 * 5);
    expect(canvas?.height).toBe(64 * 5);
  });

  it("colours each marker by its kind, wedges `@`, and rings the lock", async () => {
    await seated();
    // One `arc` per contact dot, FILLED in its kind's colour, in frame order;
    // the lock's ring is the one further `arc`, STROKED.
    const arcsThen = (next: string): Call[] =>
      fake.log.filter((c, i) => c.op === "arc" && fake.log[i + 1]?.op === next);
    const dots = arcsThen("fill");
    // The picture's own palette: hostile, friend, unknown, unknown.
    expect(dots.map((c) => c.fillStyle)).toEqual(["#e6463c", "#5a96f0", "#aaaaa2", "#aaaaa2"]);
    // `@` is a wedge: one `moveTo` and two `lineTo`s, filled in its own colour.
    expect(calls("moveTo")).toHaveLength(1);
    expect(calls("lineTo")).toHaveLength(2);
    const wedgeFill = fake.log.findIndex((c) => c.op === "closePath");
    expect(fake.log[wedgeFill + 1]).toMatchObject({ op: "fill", fillStyle: "#ffffff" });
    // The ring: stroked once, in its own colour, around BA.
    const strokes = calls("stroke");
    expect(strokes).toHaveLength(1);
    expect(strokes[0]?.strokeStyle).toBe("#fff8dc");
    const rings = arcsThen("stroke");
    expect(rings).toHaveLength(1);
    expect(rings[0]?.strokeStyle).toBe("#fff8dc");
    expect(rings[0]?.args.slice(0, 2)).toEqual(dots[0]?.args.slice(0, 2)); // BA's centre
  });

  it("labels the lock alone at 128 cells (5 px), and every marker at 64 (8 px)", async () => {
    await seated();
    // At 5 px a hostile and the lock are labelled and nothing else; BA is
    // both, so it alone, over a one-pixel halo (16b cut B.1).
    expect(texts("strokeText")).toEqual(["BA"]);
    expect(texts("fillText")).toEqual(["BA"]);
    // Zoomed in, the window clamps to the origin (x 0..63, y 0..63): every
    // marker is inside it, the cell is 8 px, and all five are labelled with
    // no halo — your own callsign first, then the contacts in frame order.
    resetLog();
    await fireEvent.click(zoomButton("zoom in"));
    const canvas = document.querySelector("canvas");
    expect(canvas?.width).toBe(64 * 8);
    // 16b cut V.1: then the spots that own their cell, LAST, in authored order
    // — `B` The Roof is under X3 and is labelled nowhere.
    expect(texts("fillText")).toEqual(["RA", "BA", "RB", "X3", "X4", "The Ford", "The Woods"]);
    expect(texts("strokeText")).toEqual([]);
    expect(document.querySelector(".legendline")?.textContent).toBe(
      "x BA  + RB  ? X3  ? X4  A The Ford  C The Woods",
    );
  });

  it("squares each spot that owns its cell, in its own colour, and no other (16b cut V.1)", async () => {
    await seated();
    // At 128 cells (the whole ground, 5 px): A and C own their cells, B is under
    // X3 — two squares, stroked on the screen, in the sand tone.
    const squares = (): Call[] => calls("strokeRect");
    expect(squares()).toHaveLength(2);
    const onScreen = document.querySelector("canvas");
    expect(squares().every((c) => c.canvas === onScreen)).toBe(true);
    expect(squares().every((c) => c.strokeStyle === "#d8c8a0")).toBe(true);
    // A at (25, 3): its centre is (127.5, 302.5) north-up at 5 px, and the side
    // is `max(4, 5 * 0.9)` = 4.5.
    expect(squares()[0]?.args).toEqual([125.25, 300.25, 4.5, 4.5]);
    // Not labelled below 6 px, so no spot name is painted.
    expect(texts("fillText")).toEqual(["BA"]);
    // A square is not a path: the lock's ring is still the one `stroke`, and a
    // spot adds no dot.
    expect(calls("stroke")).toHaveLength(1);
    expect(calls("arc")).toHaveLength(5);
    // Zoomed in (64 cells, 8 px): the same two, and now their names.
    resetLog();
    await fireEvent.click(zoomButton("zoom in"));
    expect(squares()).toHaveLength(2);
    expect(squares()[0]?.args).toEqual([25 * 8 + 4 - 3.6, (63 - 3) * 8 + 4 - 3.6, 7.2, 7.2]);
    expect(texts("fillText")).toContain("The Ford");
    expect(texts("fillText")).toContain("The Woods");
    expect(texts("fillText")).not.toContain("The Roof");
  });

  it("paints the terrain once per window: a frame after it costs one drawImage (T-33)", async () => {
    const { cockpit } = mount();
    cockpit.applyFrame(json("cockpit_frame.json"));
    cockpit.applyMap(json("arena_map.json"));
    await tick();
    // The first paint: every cell of the 96 by 64 window, once, into the cache,
    // and the cache copied onto the screen once.
    expect(calls("fillRect")).toHaveLength(96 * 64);
    expect(calls("drawImage")).toHaveLength(1);
    // The ground went into the CACHE, not onto the screen: every cell on one
    // canvas that is not the one in the document …
    const onScreen = document.querySelector("canvas");
    expect(onScreen).not.toBeNull();
    const cache = calls("fillRect")[0]!.canvas;
    expect(cache).not.toBe(onScreen);
    expect(calls("fillRect").every((c) => c.canvas === cache)).toBe(true);
    // … and it is that cache the screen copies, at its corner, BEFORE any
    // marker is drawn — so the ground is under the markers, never over them.
    const copyAt = (): number => fake.log.findIndex((c) => c.op === "drawImage");
    const firstMarker = (): number =>
      fake.log.findIndex((c) => (c.op === "arc" || c.op === "moveTo") && c.canvas === onScreen);
    // Identity, not structural equality: a canvas copied onto ITSELF must fail.
    const copiedCache = (): void => {
      const copy = calls("drawImage")[0]!;
      expect(copy.canvas).toBe(onScreen);
      expect(copy.args[0]).toBe(cache);
      expect(copy.args.slice(1)).toEqual([0, 0]);
    };
    copiedCache();
    expect(firstMarker()).toBeGreaterThan(copyAt());
    expect(calls("arc").every((c) => c.canvas === onScreen)).toBe(true);

    // The next pulse, the same window: the markers again, the ground not.
    resetLog();
    cockpit.applyFrame(json("cockpit_frame.json"));
    await tick();
    expect(calls("fillRect")).toHaveLength(0);
    expect(calls("drawImage")).toHaveLength(1);
    copiedCache();
    expect(calls("arc").length).toBeGreaterThan(0);
    expect(firstMarker()).toBeGreaterThan(copyAt());

    // A new window repaints: zoomed in, 64 by 64 at 8 px.
    resetLog();
    await fireEvent.click(zoomButton("zoom in"));
    expect(calls("fillRect")).toHaveLength(64 * 64);
    expect(calls("drawImage")).toHaveLength(1);

    // Zooming out to 256 on this ground is the same window as 128 — the whole
    // 96 by 64 at 5 px — so the step to 128 repaints and the step to 256 does not.
    resetLog();
    await fireEvent.click(zoomButton("zoom out"));
    expect(calls("fillRect")).toHaveLength(96 * 64);
    resetLog();
    await fireEvent.click(zoomButton("zoom out"));
    expect(screen.getByText("256 cells")).toBeTruthy();
    expect(calls("fillRect")).toHaveLength(0);
    expect(calls("drawImage")).toHaveLength(1);

    // A new map object is new ground, whatever the window: repainted.
    resetLog();
    cockpit.applyMap(json("arena_map.json"));
    await tick();
    expect(calls("fillRect")).toHaveLength(96 * 64);
    expect(calls("drawImage")).toHaveLength(1);
  });
});

describe("CockpitScreen, 16b cut Y.4", () => {
  it("shows a reclaim's catch-up block in the notices pane, before the frame's notices", async () => {
    const m = mount();
    const cases = JSON.parse(
      readFileSync(resolve(process.cwd(), DIR, "catchup_lines.json"), "utf8"),
    ) as { catchup: unknown; lines: string[] }[];
    m.cockpit.applyFrame({ ...json("cockpit_frame.json"), catchup: cases[0]!.catchup });
    m.cockpit.applyMap(json("arena_map.json"));
    await tick();
    const pane = document.querySelector('section[aria-label="notices"]');
    const lines = [...(pane?.querySelectorAll("p.line") ?? [])].map((p) => p.textContent);
    expect(lines[0]).toBe("Back aboard RA after 2 m 14 s away.");
    expect(lines).toEqual([...cases[0]!.lines, "X4 new contact", "BA section destroyed: turret"]);
  });
});

// **17b cut M5.5** (the M5 design note's M5.5 item 2; C-6): the mind's four
// lines drawn as the weapons section's tail — the same placement as the TUI's,
// so the headings stay five — and a click on a sealed profile the mind is not
// flying puts `MIND PROFILE <name>` in the box and sends nothing until the
// pilot presses Enter.
describe("CockpitScreen, 17b cut M5.5", () => {
  const TAIL = [
    "mind Standard Doctrine · Class I",
    "> Sniper   Line",
    "dormant while you fly",
    "you: helm sensors fire",
  ];

  /** The text of every line the weapons section prints, in order. */
  function weaponsSection(): string[] {
    const pane = document.querySelector('section[aria-label="weapons"]');
    return [...(pane?.querySelectorAll("p.line") ?? [])].map((p) => p.textContent ?? "");
  }

  it("draws the mind's four lines as the weapons section's tail", async () => {
    await seated();
    expect(weaponsSection()).toEqual([
      "rules: S1 fire; MIND RULES",
      "cannon  ready  14/20  62%",
      "machine_gun  1 s  380/500  21%",
      ...TAIL,
    ]);
    // No section is added: the headings are the five they were.
    const headings = [...document.querySelectorAll("h4")].map((h) => h.textContent);
    expect(headings).toEqual(["contacts", "status", "damage", "weapons", "notices"]);
    // The profile row: a button for each profile the mind is not flying, the
    // flown one plain text (a switch to it is refused: the review's D4), and
    // the row's text the view model's own line.
    const row = document.querySelector("p.profiles");
    expect(row?.textContent).toBe("> Sniper   Line");
    expect([...(row?.querySelectorAll("span.flown") ?? [])].map((s) => s.textContent)).toEqual([
      "Sniper",
    ]);
    const buttons = [...document.querySelectorAll("button.profile")];
    expect(buttons.map((b) => b.textContent)).toEqual(["Line"]);
    // Each says what its click puts in the box (17b cut M5.5's review).
    expect(buttons.map((b) => b.getAttribute("title"))).toEqual(["MIND PROFILE Line"]);
  });

  it("sends `MIND PROFILE <name>` directly when a sealed profile is clicked", async () => {
    const { focusComposer, app } = await seated();
    const buttons = [...document.querySelectorAll("button.profile")];
    await fireEvent.click(buttons[0]!);
    expect(app.helm).toHaveBeenLastCalledWith("MIND PROFILE Line");
    expect(focusComposer).not.toHaveBeenCalled();
    // The flown profile offers nothing: a click on it triggers no command.
    await fireEvent.click(document.querySelector("p.profiles span.flown")!);
    expect(app.helm).toHaveBeenCalledTimes(1);
  });

  it("m5_the_mind_tail_takes_the_weapons_place_on_an_unarmed_hull", async () => {
    // The drone: no weapons key, no contact odds, the unchosen slot's seal.
    const m = mount();
    const drone = json("cockpit_frame.json");
    delete drone.weapons;
    drone.rules = [];
    drone.contacts = (drone.contacts as Record<string, unknown>[]).map((c) => ({ ...c, odds: [] }));
    drone.mind = {
      name: "Standard Doctrine",
      profiles: ["Line"],
      active: 0,
      class: "I",
      core: "I",
      channels: ["helm", "sensors"],
      next_switch_ms: null,
      off: false,
    };
    m.cockpit.applyFrame(drone);
    m.cockpit.applyMap(json("arena_map.json"));
    await tick();
    expect(weaponsSection()).toEqual([
      "mind Standard Doctrine · Class I",
      "> Line",
      "dormant while you fly",
      "you: helm sensors",
    ]);
    expect(screen.queryByText("(no weapon)")).toBeNull();
    const headings = [...document.querySelectorAll("h4")].map((h) => h.textContent);
    expect(headings).toEqual(["contacts", "status", "damage", "weapons", "notices"]);
    // A set of one offers no switch (line mode: `no other is sealed to switch
    // to`): its one profile is the flown one, plain text, and no button.
    expect(document.querySelector("p.profiles span.flown")?.textContent).toBe("Line");
    expect(document.querySelector("button.profile")).toBeNull();
  });
});

// Doc 21 cut G.3c; doc 28 P2: the picture above the map is the viewer's to
// show — drawn client-side by `mush-pixel-wasm` — and is stopped when the
// screen goes.
describe("the picture", () => {
  it("is shown only on the viewer's word, and stopped when the screen goes", async () => {
    localStorage.removeItem("rustmush.picture");
    const m = await seated();
    expect(m.app.picture.on).toBe(false);
    await fireEvent.click(screen.getByRole("button", { name: "Show the picture" }));
    await tick();
    expect(m.app.picture.on).toBe(true);
    expect(localStorage.getItem("rustmush.picture")).toBe("on");
    expect(screen.getByText("Waiting for the first picture…")).toBeTruthy();
    m.unmount();
    expect(m.app.picture.on).toBe(false);
    localStorage.removeItem("rustmush.picture");
  });
});

// Doc 22 cut U.4: the damage pane opens with the pilot's own doll, the look
// grid the terminal draws, one square a drawn cell.
describe("the doll", () => {
  it("draws the fixture tank's look grid at the top of the damage pane", async () => {
    await seated();
    const doll = screen.getByRole("img", { name: "Tracked tank armor" });
    expect(doll.getAttribute("viewBox")).toBe("0 0 24 16");
    // 24 x 16 less the gaps between the tracks and the hull.
    expect(doll.querySelectorAll("rect").length).toBe(24 * 16 - 2 * 16);
  });
});

describe("interactive cockpit controls", () => {
  it("shows Startup button when power is off and sends STARTUP", async () => {
    const { cockpit, app } = await seated();
    expect(screen.queryByRole("button", { name: "Startup" })).toBeNull();
    cockpit.applyFrame({ ...json("cockpit_frame.json"), power: "off" });
    await tick();
    const btn = screen.getByRole("button", { name: "Startup" });
    await fireEvent.click(btn);
    expect(app.helm).toHaveBeenLastCalledWith("STARTUP");
  });

  it("arms auto-target with LOCK nearest WHEN nolock, and disarms only a slot the frame shows", async () => {
    const { app, cockpit } = await seated();
    const helm = vi.mocked(app.helm);
    const btn = (): HTMLElement => screen.getByRole("button", { name: "Auto-target" });
    expect(btn().getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(btn());
    expect(helm).toHaveBeenLastCalledWith("LOCK nearest WHEN nolock");
    // No frame has shown the rule's slot yet: the disarm names none, never a
    // guessed one (slot 1 is the fixture's fire rule).
    const sent = helm.mock.calls.length;
    await fireEvent.click(btn());
    expect(helm.mock.calls.length).toBe(sent);
    expect(btn().getAttribute("aria-pressed")).toBe("false");

    // A frame showing the rule: the button follows it, and removes that slot.
    const lockRule = { slot: 3, rule: { action: "lock" }, text: "locks the nearest contact" };
    cockpit.applyFrame({ ...json("cockpit_frame.json"), rules: [lockRule] });
    await tick();
    expect(btn().getAttribute("aria-pressed")).toBe("true");
    await fireEvent.click(btn());
    expect(helm).toHaveBeenLastCalledWith("MIND RULE 3 OFF");

    // Armed here, then removed from the terminal: the button follows the frame.
    await fireEvent.click(btn());
    expect(btn().getAttribute("aria-pressed")).toBe("true");
    cockpit.applyFrame({ ...json("cockpit_frame.json"), rules: [] });
    await tick();
    expect(btn().getAttribute("aria-pressed")).toBe("false");
  });

  it("follows the frame's fire rule: removes its slot, then arms FIRE ALL WHEN odds >= 60 and re-sends on a change", async () => {
    const { app } = await seated();
    const toggle = screen.getByLabelText("weapons free toggle");
    // The fixture's cannon holds a fire rule in slot 1: the button shows it
    // armed, and its disarm removes that slot alone (`FIRE ALL OFF` would take
    // a hold rule with it).
    expect(toggle.getAttribute("aria-pressed")).toBe("true");
    await fireEvent.click(toggle);
    expect(app.helm).toHaveBeenLastCalledWith("MIND RULE 1 OFF");
    expect(toggle.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(toggle);
    expect(app.helm).toHaveBeenLastCalledWith("FIRE ALL WHEN odds >= 60 AND target = best_hostile");

    const select = screen.getByLabelText("weapons free weapon") as HTMLSelectElement;
    await fireEvent.change(select, { target: { value: "cannon" } });
    expect(app.helm).toHaveBeenLastCalledWith("FIRE cannon WHEN odds >= 60 AND target = best_hostile");

    const slider = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    await fireEvent.change(slider, { target: { value: "75" } });
    expect(app.helm).toHaveBeenLastCalledWith("FIRE cannon WHEN odds >= 75 AND target = best_hostile");

    // B-450: a drag moves the figure at every step and sends the rule once, at its end.
    vi.mocked(app.helm).mockClear();
    await fireEvent.input(slider, { target: { value: "80" } });
    await fireEvent.input(slider, { target: { value: "85" } });
    expect(document.querySelector(".wf-odds")?.textContent).toBe(">=85%");
    expect(app.helm).not.toHaveBeenCalled();
    await fireEvent.change(slider, { target: { value: "85" } });
    expect(vi.mocked(app.helm).mock.calls).toEqual([["FIRE cannon WHEN odds >= 85 AND target = best_hostile"]]);
  });

  it("B-450: with no rule armed the odds, the presets and the mount list send nothing, and the toggle opens fire", async () => {
    const { cockpit, app } = await seated();
    cockpit.applyFrame({ ...json("cockpit_frame.json"), rules: [], weapons_free: false });
    await tick();
    vi.mocked(app.helm).mockClear();
    const [slider] = screen.getAllByLabelText("weapons free odds") as HTMLInputElement[];
    await fireEvent.input(slider!, { target: { value: "75" } });
    await fireEvent.change(slider!, { target: { value: "75" } });
    await fireEvent.change(screen.getByLabelText("weapons free weapon"), { target: { value: "cannon" } });
    const preset = screen.getByRole("button", { name: "80%" });
    expect(preset.title).toBe("Set the odds to 80%");
    await fireEvent.click(preset);
    expect(app.helm).not.toHaveBeenCalled();

    // The values wait for the one control that arms the rule.
    await fireEvent.click(screen.getByLabelText("weapons free toggle"));
    expect(vi.mocked(app.helm).mock.calls).toEqual([["FIRE FREE"], ["FIRE cannon WHEN odds >= 80 AND target = best_hostile"]]);
  });

  it("orders SPEED <kph> QUIET when dragging the speed slider", async () => {
    const { app } = await seated();
    const slider = screen.getByLabelText("speed slider") as HTMLInputElement;
    await fireEvent.input(slider, { target: { value: "35" } });
    expect(app.helm).toHaveBeenLastCalledWith("SPEED 35 QUIET");
  });

  it("forces FIRE <weapon> when a weapon row is clicked", async () => {
    const { app } = await seated();
    const weaponBtns = [...document.querySelectorAll("button.weapon-btn")];
    expect(weaponBtns).toHaveLength(2);
    expect(weaponBtns[0]?.classList.contains("ready")).toBe(true);
    expect(weaponBtns[1]?.classList.contains("cycling")).toBe(true);
    await fireEvent.click(weaponBtns[0]!);
    expect(app.helm).toHaveBeenLastCalledWith("FIRE cannon");
    await fireEvent.click(weaponBtns[1]!);
    expect(app.helm).toHaveBeenLastCalledWith("FIRE machine_gun");
  });

  it("sends SPEED 0 QUIET from Stop button and FIRE ALL from Volley button", async () => {
    const { app } = await seated();
    await fireEvent.click(screen.getByRole("button", { name: "Stop" }));
    expect(app.helm).toHaveBeenLastCalledWith("SPEED 0 QUIET");
    await fireEvent.click(screen.getByRole("button", { name: "Volley" }));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE ALL");
  });

  it("clears a standing rule slot when its rule pill is clicked and toggles EMCON on ECM hulls", async () => {
    const { cockpit, app } = await seated();
    const rulePills = [...document.querySelectorAll("button.rule-pill")];
    expect(rulePills.map((b) => b.textContent?.replace(/\s+/g, " ").trim())).toEqual([
      "S1 fire ×",
    ]);
    await fireEvent.click(rulePills[0]!);
    expect(app.helm).toHaveBeenLastCalledWith("MIND RULE 1 OFF");

    expect(screen.queryByRole("button", { name: "EMCON" })).toBeNull();
    cockpit.applyFrame({ ...json("cockpit_frame.json"), ecm: "off" });
    await tick();
    const emconBtn = screen.getByRole("button", { name: "EMCON" });
    await fireEvent.click(emconBtn);
    expect(app.helm).toHaveBeenLastCalledWith("EMCON on");
    cockpit.applyFrame({ ...json("cockpit_frame.json"), ecm: "on" });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "EMCON" }));
    expect(app.helm).toHaveBeenLastCalledWith("EMCON off");

    // A rig's line is one more status row under them: EMCON stays on the scope
    // row and auto-target on the lock row, not on whichever rows come last.
    const rowOf = (name: string): string =>
      screen.getByRole("button", { name }).closest(".status-row")?.querySelector(".line")?.textContent ?? "";
    expect(rowOf("EMCON")).toMatch(/^scope /);
    expect(rowOf("Auto-target")).toMatch(/^(Lock |No lock)/);
    cockpit.applyFrame({ ...json("cockpit_frame.json"), ecm: "on", rig: { line: "rig R1  boring" } });
    await tick();
    expect(document.querySelectorAll(".status-row .line").length).toBeGreaterThan(0);
    expect([...document.querySelectorAll(".status-row .line")].at(-1)?.textContent).toBe("rig R1  boring");
    expect(rowOf("EMCON")).toMatch(/^scope /);
    expect(rowOf("Auto-target")).toMatch(/^(Lock |No lock)/);
  });

  it("highlights the locked contact row and drives to spots or double-clicked map cells", async () => {
    const { app } = await seated();
    const contacts = [...document.querySelectorAll(".contact")];
    expect(contacts[0]?.classList.contains("locked")).toBe(true);
    expect(contacts[1]?.classList.contains("locked")).toBe(false);

    const spotBtn = screen.getByRole("button", { name: "A The Ford" });
    await fireEvent.click(spotBtn);
    expect(app.helm).toHaveBeenLastCalledWith("DRIVE A");

    const canvas = document.querySelector("canvas") as HTMLCanvasElement;
    canvas.getBoundingClientRect = () =>
      ({
        left: 0,
        top: 0,
        width: canvas.width,
        height: canvas.height,
      }) as DOMRect;
    await fireEvent.dblClick(canvas, { clientX: 60 * 5 + 2, clientY: (64 - 1 - 40) * 5 + 2 });
    expect(app.helm).toHaveBeenLastCalledWith("DRIVE 60,40");
  });

  it("Wave 209: Tab / Shift+Tab cycles live hostiles and action bar shows Cycle Lock + hostile index", async () => {
    const { cockpit, app } = await seated();
    const base = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = [
      {
        designator: "F1",
        alias: null,
        class: "scout",
        bearing_deg: 10,
        relative_deg: 10,
        band: "near",
        range_m: 120,
        age_ms: 0,
        age_s: 0,
        moving: false,
        cell: [62, 42],
        friendly: true,
        relation: "friend",
        party: "B",
        condition: null,
        aspect: "front",
        reads_dead: false,
        odds: [],
        fatal: null,
      },
      {
        designator: "H1",
        alias: null,
        class: "tank",
        bearing_deg: 45,
        relative_deg: 45,
        band: "medium",
        range_m: 320,
        age_ms: 0,
        age_s: 0,
        moving: false,
        cell: [65, 45],
        friendly: false,
        relation: "hostile",
        party: "R",
        condition: null,
        aspect: "front",
        reads_dead: false,
        odds: [],
        fatal: null,
      },
      {
        designator: "H2",
        alias: null,
        class: "tank",
        bearing_deg: 90,
        relative_deg: 90,
        band: "medium",
        range_m: 410,
        age_ms: 0,
        age_s: 0,
        moving: false,
        cell: [68, 40],
        friendly: false,
        relation: "hostile",
        party: "R",
        condition: null,
        aspect: "left",
        reads_dead: false,
        odds: [],
        fatal: null,
      },
    ];
    cockpit.applyFrame({
      ...base,
      contacts,
      lock_designator: "H1",
      lock_percent: 84,
    });
    await tick();

    const cycleBtn = screen.getByRole("button", { name: /Cycle Lock/i });
    expect(cycleBtn.textContent).toContain("1/2 · 84%");

    // The sealed mind card is a native dialog, and Tab is its own while it is open.
    const native = document.createElement("dialog");
    native.open = true;
    document.body.append(native);
    await fireEvent.keyDown(window, { key: "Tab" });
    expect(app.focusComposer).not.toHaveBeenCalled();
    native.remove();

    await fireEvent.keyDown(window, { key: "Tab" });
    expect(app.focusComposer).toHaveBeenLastCalledWith("lock H2");

    await fireEvent.keyDown(window, { key: "Tab", shiftKey: true });
    expect(app.focusComposer).toHaveBeenLastCalledWith("lock H2");
  });

  it("Wave X: renders locked target dossier, thermal bar, per-weapon telemetry & arming, and combat event pills", async () => {
    const { app } = await seated();
    // Locked target dossier for fixture lock BA
    const dossier = screen.getByLabelText("locked target dossier");
    expect(dossier.textContent).toContain("Target BA");
    expect(dossier.textContent).toContain("Best: cannon");

    await fireEvent.click(screen.getByRole("button", { name: "Face Target" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^HEADING \d+ QUIET$/));

    await fireEvent.click(screen.getByRole("button", { name: "Squad Engage" }));
    expect(app.helm).toHaveBeenLastCalledWith("ORDER ALL ENGAGE BA");

    // Thermal bar present
    const thermal = screen.getByLabelText("thermal telemetry");
    expect(thermal.textContent).toContain("Heat");

    // Per-weapon arming controls: cannon is armed in S1, machine_gun is unarmed
    await fireEvent.click(screen.getByRole("button", { name: "Disarm cannon" }));
    expect(app.helm).toHaveBeenLastCalledWith("MIND RULE 1 OFF");

    await fireEvent.click(screen.getByRole("button", { name: "Arm machine_gun" }));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE machine_gun WHEN odds >= 60 AND target = best_hostile");

    // Combat event flash pills summarize fixture notices
    const events = screen.getByLabelText("combat event flash");
    expect(events.textContent).toContain("BA");
  });

  it("Wave Y: sends speed presets, cardinal headings, terrain intel, squad orders, and hull posture", async () => {
    const { app } = await seated();

    // Speed preset & compass heading buttons
    await fireEvent.click(screen.getByRole("button", { name: "50%" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^SPEED \d+ QUIET$/));

    await fireEvent.click(screen.getByRole("button", { name: "Heading East" }));
    expect(app.helm).toHaveBeenLastCalledWith("HEADING 90 QUIET");

    // Terrain cover telemetry renders from arena.map
    const terrain = screen.getByLabelText("terrain cover telemetry");
    expect(terrain.textContent).toContain("Ground:");

    // Squad tactical orders & mind hull posture
    await fireEvent.click(screen.getByRole("button", { name: "Squad Withdraw" }));
    expect(app.helm).toHaveBeenLastCalledWith("ORDER ALL WITHDRAW");

    await fireEvent.click(screen.getByRole("button", { name: "Squad Screen" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^ORDER ALL SCREEN \d+$/));

    await fireEvent.click(screen.getByRole("button", { name: "Guard" }));
    expect(app.helm).toHaveBeenLastCalledWith("MIND POSTURE guard");

    // Wave AD: Drive Hold / Off and visual armor & structure bars
    await fireEvent.click(screen.getByRole("button", { name: "Drive Off" }));
    expect(app.helm).toHaveBeenLastCalledWith("DRIVE OFF");
    expect(document.querySelectorAll(".sec-bar-fill").length).toBeGreaterThan(0);
    expect(document.querySelectorAll(".facet-bar-fill").length).toBeGreaterThan(0);

    // Wave AI: Contact filter tabs & 1-click Lock Best hostile
    const initialCount = document.querySelectorAll(".contact").length;
    await fireEvent.click(screen.getByRole("button", { name: "Hostiles" }));
    expect(document.querySelectorAll(".contact").length).toBeLessThan(initialCount);
    await fireEvent.click(screen.getByRole("button", { name: /^Lock Best \(/i }));
    expect(app.helm).toHaveBeenLastCalledWith("LOCK BA");

    // Wave AJ: Squad Support order & 1-click Clear All Rules
    await fireEvent.click(screen.getByRole("button", { name: "Squad Support" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^ORDER ALL SUPPORT [A-Z0-9]+$/));
    const clearBtn = screen.queryByRole("button", { name: "Clear All Rules" });
    if (clearBtn) {
      await fireEvent.click(clearBtn);
      expect(app.helm).toHaveBeenCalledWith(expect.stringMatching(/^MIND RULE \d+ OFF$/));
    }
  });

  // Review T-13: Split heavy multi-wave test and give explicit timeouts so loaded CI never hits the 5s default.
  it("Wave AX–BH: weapon readiness pill, dossier Fire Best/Intercept, Keys help, ECM jamming, Vent, stances, Volley & catchup", async () => {
    const { cockpit, app } = await seated();

    // Live weapon readiness summary pill in weapons pane
    const readyPill = screen.getByLabelText("weapon readiness summary");
    expect(readyPill.textContent).toContain("1/2 ready");
    expect(readyPill.textContent).toContain("rds");

    // Target dossier 1-click Fire Best & Intercept buttons
    await fireEvent.click(screen.getByRole("button", { name: "Fire cannon" }));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE cannon");
    await fireEvent.click(screen.getByRole("button", { name: "Intercept" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^DRIVE \d+,\d+$/));

    // Collapsible Keys ? controls reference strip
    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    expect(screen.getByLabelText("ground combat keyboard controls").textContent).toContain("Cycle Hostile Lock");

    // Critical alerts: ECM jamming + Overheat emergency Vent (Hold + Stop) macro
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      heat: { heat: 96, max: 100, overheated: true },
      receiver: { budget: 40, budget_max: 100, reach_percent: 40 },
    });
    await tick();
    const alertBar = screen.getByLabelText("critical cockpit alerts");
    expect(alertBar.textContent).toContain("Sensors Jammed");
    expect(alertBar.textContent).toContain("40% reach");
    expect(alertBar.textContent).toContain("Overheated");
    await fireEvent.click(screen.getByRole("button", { name: "Vent (Hold + Stop)" }));
    expect(app.helm).toHaveBeenCalledWith("FIRE HOLD");
    expect(app.helm).toHaveBeenCalledWith("SPEED 0 QUIET");

    // Wave AY: Dynamic Hold / Objective telemetry pill & 1-click Drive Obj
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      cell: [10, 10],
      objective: { cell: [20, 10], letter: "A", radius_cells: 4 },
    });
    await tick();
    expect(screen.getByLabelText("ground objective telemetry").textContent).toBe("Obj A: 100m @ 090°");
    await fireEvent.click(screen.getByRole("button", { name: "Drive Obj" }));
    expect(app.helm).toHaveBeenLastCalledWith("DRIVE A");

    // Wave AZ: Live observer-safe sensor force tally pill
    expect(screen.getByLabelText("sensor force tally").textContent).toContain("Sensors:");

    // Wave BA: 1-click Flank L / Flank R (+/-45 deg off locked target bearing)
    await fireEvent.click(screen.getByRole("button", { name: "Flank L" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^HEADING \d+ QUIET$/));
    await fireEvent.click(screen.getByRole("button", { name: "Flank R" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^HEADING \d+ QUIET$/));

    // Wave BB: Target dossier range advice badge + 1-click Break (180 deg disengage heading)
    expect(document.querySelector(".dossier-range-advice")?.textContent).toMatch(/Range Optimal|Close \d+m/);
    await fireEvent.click(screen.getByRole("button", { name: "Break" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^HEADING \d+ QUIET$/));

    // Wave BC: 1-click Ambush & Assault ground stance presets (on ECM-equipped hull)
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      ecm: "on",
    });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Ambush" }));
    expect(app.helm).toHaveBeenCalledWith("EMCON off");
    expect(app.helm).toHaveBeenCalledWith("FIRE HOLD");
    expect(app.helm).toHaveBeenCalledWith("SPEED 0 QUIET");
    await fireEvent.click(screen.getByRole("button", { name: "Assault" }));
    expect(app.helm).toHaveBeenCalledWith("EMCON on");
    expect(app.helm).toHaveBeenCalledWith("FIRE FREE");

    // Wave BE: Stale sensor plot warning badge on locked target dossier
    const baseFrame = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseFrame,
      contacts: baseFrame.contacts.map((c) => ({ ...c, age_ms: 14000 })),
    });
    await tick();
    expect(screen.getByLabelText("stale sensor plot warning").textContent).toContain("Stale plot (14s)");

    // Wave BF: 1-click thermally-safe coordinated Volley button in target dossier
    const volleyFrame = json("cockpit_frame.json") as { weapons: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...volleyFrame,
      lock_range_m: 240,
      heat: { heat: 10, max: 100, overheated: false },
      weapons: volleyFrame.weapons.map((w) => ({ ...w, ready: true, ready_in_ms: 0 })),
    });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /^Volley \(/i }));
    expect(app.helm).toHaveBeenCalledWith("FIRE cannon");
    expect(app.helm).toHaveBeenCalledWith("FIRE machine_gun");

    // Wave BG: Live active standing order HUD pill
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      order: {
        squad: "alpha",
        objective: "HOLD",
        target: null,
        to: [14, 18],
        facing_mdeg: null,
        of: null,
        hold_fire: true,
        max_range_band: null,
        expires_in_ms: 30000,
      },
    });
    await tick();
    expect(screen.getByLabelText("active standing order").textContent).toBe(
      "Order: Hold (14,18) · Hold Fire · 30s",
    );

    // Wave BH: Dismissible hull reclaim catch-up summary banner
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      catchup: {
        away_s: 42,
        cell_then: [10, 10],
        cell_now: [12, 11],
        power_then: "online",
        power_now: "online",
        wreck: false,
        contacts_new: ["B1", "B2"],
        contacts_lost: ["B3"],
        contacts_more: 0,
        sections: [],
        sections_more: 0,
        rounds_spent: [{ weapon: "cannon", rounds: 3 }],
        rounds_more: 0,
        machine: null,
      },
    });
    await tick();
    const catchupEl = screen.getByLabelText("hull reclaim catch-up summary");
    expect(catchupEl.textContent).toContain("Reclaimed after 42s away");
    expect(catchupEl.textContent).toContain("3 rds spent");
    await fireEvent.click(catchupEl.querySelector("button")!);
    await tick();
    expect(screen.queryByLabelText("hull reclaim catch-up summary")).toBeNull();
  }, 15_000);

  it("Waves BI–BS: hull armor advisory, sensor scope, relative arc, and contact relation badges", async () => {
    const { cockpit, app } = await seated();

    // Wave BI: Own-hull armor advisory pill + 1-click Angle Left/Right when front armor stripped
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      sections: [
        {
          id: "hull",
          condition: "scarred",
          internals: 60,
          internals_max: 60,
          facets: [
            { id: "front", armor: 40, armor_max: 400 },
            { id: "left", armor: 260, armor_max: 300 },
            { id: "right", armor: 150, armor_max: 300 },
          ],
        },
      ],
    });
    await tick();
    expect(screen.getByLabelText("own hull armor advisory").textContent).toContain("Weak Front 10%");
    await fireEvent.click(screen.getByRole("button", { name: "Angle Left" }));
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^HEADING \d+ QUIET$/));

    // Wave BJ: Closest hostile threat / rear-flank ambush pill with 1-click LOCK
    const threatBtn = screen.getByLabelText("closest hostile threat advisory");
    expect(threatBtn.textContent).toMatch(/(Threat|Nearest Foe): /);
    await fireEvent.click(threatBtn);
    expect(app.helm).toHaveBeenLastCalledWith(expect.stringMatching(/^LOCK /));

    // Wave BK: Exposed rear armor opportunity target pill with 1-click LOCK
    const baseRearFrame = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseRearFrame,
      lock_designator: "B9",
      contacts: baseRearFrame.contacts.map((c, idx) =>
        idx === 0 ? { ...c, designator: "B2", friendly: false, relation: "hostile", aspect: "rear", range_m: 180 } : c,
      ),
    });
    await tick();
    const rearBtn = screen.getByLabelText("exposed rear armor target opportunity");
    expect(rearBtn.textContent).toContain("Rear Exposed: B2");
    await fireEvent.click(rearBtn);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK B2");

    // Wave BL: Thermal margin readout displayed inside thermal telemetry meter
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      heat: { heat: 64, max: 100, overheated: false },
    });
    await tick();
    expect(screen.getByLabelText("thermal telemetry").textContent).toContain("Margin 36");

    // Wave BM: Top-of-cockpit urgent pending detachment order quick-ack banner
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      detachment: {
        id: "7",
        revision: "1",
        term: "2",
        leader_slot: 1,
        slots: [
          { slot: 1, callsign: "R1", pilot: "Lead", controller: "player", order_prefill: "ORDER DT:7:1:2 1 " },
        ],
        all_order_prefill: "ORDER DT:7:1:2 ALL ",
        my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: null },
        wilco_command: "WILCO DT:7:1 4",
        negative_command: "NEGATIVE DT:7:1 4",
      },
    });
    await tick();
    const orderAlert = screen.getByLabelText("pending detachment order alert");
    expect(orderAlert.textContent).toContain("Pending Order (R1): HOLD RIDGE B");
    await fireEvent.click(screen.getByRole("button", { name: "Ack Wilco" }));
    expect(app.helm).toHaveBeenLastCalledWith("WILCO DT:7:1 4");
    await fireEvent.click(screen.getByRole("button", { name: "Decline Order" }));
    expect(app.helm).toHaveBeenLastCalledWith("NEGATIVE DT:7:1 4");

    // Wave BN: Match Compact odds floor badge + per-weapon cycling countdown & Dry/Low ammo pills
    const baseBnFrame = json("cockpit_frame.json") as { weapons: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseBnFrame,
      odds_floor_permille: 350,
      weapons: baseBnFrame.weapons.map((w, idx) =>
        idx === 0 ? { ...w, ready: false, ready_in_ms: 2400, rounds: 0, rounds_max: 20 } : w,
      ),
    });
    await tick();
    expect(screen.getByLabelText("match odds floor").textContent).toBe("Floor 35%");
    const wpnTelemetry = document.querySelector(".weapon-telemetry");
    expect(wpnTelemetry?.textContent).toContain("Cycling 2.4s");
    expect(wpnTelemetry?.textContent).toContain("Dry");

    // Wave BO: unclassified contact advisory (X3 at 200m in fixture). B-121: it is no button,
    // because `SCAN` cannot identify a contact
    cockpit.applyFrame(json("cockpit_frame.json"));
    await tick();
    const scanAdvBtn = screen.getByLabelText("unscanned contact advisory");
    expect(scanAdvBtn.textContent).toBe("Unid X3 (200m): close to identify");
    expect(scanAdvBtn.tagName).toBe("SPAN");

    // Wave BP: Crippled target finish-off opportunity pill with 1-click LOCK
    const baseBpFrame = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseBpFrame,
      lock_designator: "B9",
      contacts: baseBpFrame.contacts.map((c, idx) =>
        idx === 0
          ? { ...c, designator: "B2", friendly: false, relation: "hostile", range_m: 195, condition: { table: 0, bands: "gyrd", age_ms: 400 } }
          : c,
      ),
    });
    await tick();
    const finishBtn = screen.getByLabelText("crippled target finish opportunity");
    expect(finishBtn.textContent).toContain("Finish Crippled: B2 (195m");
    await fireEvent.click(finishBtn);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK B2");

    // Wave BQ: Live sensor scope & ECM jammer posture pill
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      scope: "hostile",
      ecm: "on",
    });
    await tick();
    expect(screen.getByLabelText("sensor scope and ecm posture").textContent).toBe(
      "Scope: Hostile · ECM Jamming",
    );

    // Wave BR: Locked target relative arc callout & match mode pill
    const baseBrFrame = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseBrFrame,
      mode: "hold",
      lock_designator: "BA",
      contacts: baseBrFrame.contacts.map((c) =>
        c["designator"] === "BA" ? { ...c, relative_deg: -62 } : c,
      ),
    });
    await tick();
    expect(screen.getByLabelText("arena match mode").textContent).toBe("Mode: Hold");
    expect(screen.getByLabelText("locked target relative arc").textContent).toBe("Port 62°");

    // Wave BS: Contact rows carry relation tone + Rear / Crit tactical micro-badges
    const baseBsFrame = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...baseBsFrame,
      contacts: baseBsFrame.contacts.map((c) =>
        c["designator"] === "BA"
          ? { ...c, relation: "hostile", aspect: "rear", condition: { table: 0, bands: "gyr", age_ms: 400 } }
          : c,
      ),
    });
    await tick();
    const baRow = [...document.querySelectorAll(".contact")].find((el) =>
      el.querySelector(".desig")?.textContent === "BA",
    );
    expect(baRow?.getAttribute("data-relation")).toBe("hostile");
    expect(baRow?.textContent).toContain("Rear");
    expect(baRow?.textContent).toContain("Crit");
  }, 15_000);

  it("Waves BT–CJ: mind posture, sections, motor/hold, impact flash, compass tape, hull integrity & stale rescan", async () => {
    const { cockpit, app } = await seated();

    // Wave BT: Sealed mind profile & ROM fallback pill in cockpit bar
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      mind: {
        name: "Standard Doctrine",
        profiles: ["hold", "aggressive"],
        active: 1,
        class: "II",
        core: "II",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: 42000,
        off: false,
      },
    });
    await tick();
    expect(screen.getByLabelText("sealed mind status").textContent).toBe("Mind: aggressive (II)");
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      mind: {
        name: null,
        profiles: ["hold"],
        active: 0,
        class: "II",
        core: "II",
        channels: ["helm"],
        next_switch_ms: null,
        off: true,
      },
    });
    await tick();
    expect(screen.getByLabelText("sealed mind status").textContent).toBe("Mind: ROM Fallback");

    // Wave BU: Section health summary in damage pane & Ship-Sim drill leader badge
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      sections: [
        { id: "hull", condition: "intact", internals: 60, internals_max: 60, facets: [] },
        { id: "turret", condition: "crippled", internals: 15, internals_max: 60, facets: [] },
        { id: "drive", condition: "destroyed", internals: 0, internals_max: 40, facets: [] },
      ],
      ship_sim: {
        rig_name: "Sim Pod",
        hull_name: "Phoenix",
        ship_class: "Dray",
        mode: "drill",
        active_drill: "gauntlet",
        drill_title: "Gauntlet",
        target_s: 90,
        my_best_score: 820,
        my_best_rank: 2,
        leader_pilot: "Kestrel",
        leader_score: 940,
        leader_elapsed_s: 72,
        relay_delay_s: 0,
        docked: true,
        voyage_dest: null,
        voyage_eta_s: null,
        voyage_pct: null,
        voyage_summary: null,
      },
    });
    await tick();
    expect(screen.getByLabelText("section health summary").textContent).toBe(
      "Sections: 1/3 Intact · 1 Crit · 1 Lost",
    );
    expect(screen.getByLabelText("drill leaderboard leader").textContent).toBe(
      "Leader: Kestrel (940 · 01:12)",
    );

    // Wave BV: Live autopilot motor status, hull posture pill, and 1-click Hold Here / Release Drive
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      motor: { goal: "B", outcome: null },
      posture: "guard",
    });
    await tick();
    expect(screen.getByLabelText("ground autopilot motor status").textContent).toBe(
      "Auto-Drive: B",
    );
    expect(screen.getByLabelText("ground hull posture").textContent).toBe("Posture: Guard");
    await fireEvent.click(screen.getByRole("button", { name: "Hold Here" }));
    expect(app.helm).toHaveBeenLastCalledWith("drive hold");
    await fireEvent.click(screen.getByRole("button", { name: "Release Drive" }));
    expect(app.helm).toHaveBeenLastCalledWith("drive off");

    // Wave BW: Hold Fire conflict alert when locked with weapons_free === false + 1-click Set Weapons Free
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      power: "online",
      weapons_free: false,
      lock_designator: "BA",
      heat: { heat: 10, max: 100, overheated: false },
    });
    await tick();
    expect(screen.getByLabelText("critical cockpit alerts").textContent).toContain("Hold Fire Active");
    await fireEvent.click(screen.getByRole("button", { name: "Set Weapons Free" }));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE FREE");

    // Wave BX: 1-click Evade Break macro turns 180° opposite locked target and sets max speed
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      max_speed_kph: 72,
      lock_designator: "BA",
    });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Evade Break" }));
    expect(app.helm).toHaveBeenLastCalledWith("SPEED 72 QUIET");

    // Wave CA: Incoming hull impact / breach flash banner inside Damage pane
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      notices: [{ kind: "section_lost", section: "turret" }],
    });
    await tick();
    expect(screen.getByLabelText("incoming hull impact").textContent).toBe("Breach: Turret Lost!");
    expect(document.querySelector(".damage-pane")?.getAttribute("data-impact")).toBe("breach");

    // Wave CC: Live visible force-balance momentum pill (`Outnumbered 1v2`)
    const ccBase = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...ccBase,
      contacts: [
        { ...ccBase.contacts[0], designator: "B1", friendly: false, relation: "hostile", reads_dead: false },
        { ...ccBase.contacts[0], designator: "B2", friendly: false, relation: "hostile", reads_dead: false },
      ],
    });
    await tick();
    expect(screen.getByLabelText("ground force balance").textContent).toBe("Outnumbered 1v2");

    // Wave CD: Per-weapon armed trigger specification pill (`Auto #1 >=65% · rear · keep 2 · <=350m`)
    const cdBase = json("cockpit_frame.json") as { weapons: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...cdBase,
      weapons: [
        {
          ...cdBase.weapons[0],
          armed: {
            slot: 1,
            target: "lock",
            min_permille: 650,
            percent: 65,
            aspects: ["rear"],
            keeps: 2,
            min_range_m: null,
            max_range_m: 350,
          },
        },
        ...cdBase.weapons.slice(1),
      ],
    });
    await tick();
    const firstWpnId = String(cdBase.weapons[0]?.id ?? "cannon");
    expect(screen.getByLabelText(`armed trigger for ${firstWpnId}`).textContent).toBe(
      "Auto #1 >=65% · rear · keep 2 · <=350m",
    );

    // Wave CE: Per-contact relative bearing arc tag (`Port 60°`) on flanking contacts
    const ceBase = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...ceBase,
      contacts: [
        { ...ceBase.contacts[0], designator: "B9", friendly: false, relation: "hostile", relative_deg: -60, reads_dead: false },
      ],
    });
    await tick();
    expect(screen.getByLabelText("relative arc for B9").textContent).toBe("Port 60°");

    // Wave CG: Live detachment roster composition summary pill in squad tactics bar
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      detachment: {
        id: "42",
        revision: "7",
        term: "3",
        leader_slot: 1,
        all_order_prefill: "ORDER DT:42:7:3 ALL ",
        my_order: null,
        wilco_command: null,
        negative_command: null,
        slots: [
          { slot: 1, callsign: "R1", pilot: "Ada", controller: "player", order_prefill: "ORDER DT:42:7:3 1 " },
          { slot: 2, callsign: "R2", pilot: null, controller: "automated", order_prefill: "ORDER DT:42:7:3 2 " },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("detachment roster summary").textContent).toBe(
      "Squad 2 (1P/1AI) · Leader R1",
    );

    // Wave CH: Kill-shot critical fatal-section highlight on locked scanned target
    const chBase = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...chBase,
      lock_designator: "BA",
      scan_tables: [["hull", "turret", "drive"]],
      contacts: [
        {
          ...chBase.contacts[0],
          designator: "BA",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          fatal: ["turret"],
          condition: { table: 0, bands: "grg", age_ms: 1000 },
        },
      ],
    });
    await tick();
    expect(screen.getByLabelText("critical fatal section").textContent).toContain("Kill Shot: turret critical!");

    // Wave CI: Ground Combat live heading compass tape with locked target marker
    const compassEl = screen.getByLabelText("ground heading compass tape");
    expect(compassEl.textContent).toMatch(/\d{3}°\s+[NESW]{1,2}/);
    expect(document.querySelector(".compass-pip.locked")).not.toBeNull();

    // Wave CJ: Aggregate Own Hull Integrity meter bar & Stale Target Plot alert, which offers no scan (B-121)
    const cjBase = json("cockpit_frame.json") as { contacts: Array<Record<string, unknown>> };
    cockpit.applyFrame({
      ...cjBase,
      power: "online",
      weapons_free: true,
      lock_designator: "BA",
      sections: [
        { id: "hull", condition: "intact", internals: 60, internals_max: 60, facets: [] },
        { id: "turret", condition: "crippled", internals: 15, internals_max: 60, facets: [] },
        { id: "drive", condition: "destroyed", internals: 0, internals_max: 40, facets: [] },
      ],
      contacts: [
        { ...cjBase.contacts[0], designator: "BA", friendly: false, relation: "hostile", reads_dead: false, age_ms: 14_000 },
      ],
    });
    await tick();
    expect(screen.getByLabelText("own hull integrity").textContent).toContain("Hull Integrity 47%");
    expect(screen.getByLabelText("critical cockpit alerts").textContent).toContain("Stale Target Plot");
    expect(screen.getByLabelText("critical cockpit alerts").textContent).toContain("close the range");
    expect(screen.queryByRole("button", { name: "Rescan Target" })).toBeNull();
  });

  it("Wave CK: post-combat wreck debrief 1-click Copy Debrief copies summary and updates label", async () => {
    const { cockpit } = await seated();
    // jsdom draws no `<dialog>`.
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
      this.open = true;
    };
    const writeText = vi.fn().mockRejectedValueOnce(new Error("denied")).mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText },
      configurable: true,
    });

    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      match: 88,
      mode: "skirmish",
      wreck: true,
      t_ms: 95_000,
      heat: { heat: 74, max: 100, overheated: false },
    });
    await tick();

    // B-120: a pilot in a wreck is in a match still running, and the server refuses its replay.
    expect(screen.queryByRole("button", { name: "Watch Replay" })).toBeNull();

    const copyBtn = screen.getByLabelText("copy ground combat debrief");
    expect(copyBtn.textContent).toBe("Copy Debrief");
    // B-319: a refused copy shows the text, and the button does not say that it was copied.
    await fireEvent.click(copyBtn);
    const byHand = (await screen.findByLabelText("text to copy")) as HTMLTextAreaElement;
    expect(byHand.value).toBe(writeText.mock.calls[0]?.[0]);
    expect(copyBtn.textContent).toBe("Copy Debrief");

    await fireEvent.click(copyBtn);
    expect(writeText).toHaveBeenCalledTimes(2);
    expect(writeText.mock.calls[0]?.[0]).toContain("Match 88 Debrief (skirmish)");
    expect(writeText.mock.calls[0]?.[0]).toContain(" · 2/3 shots hit (66%), 0 kills · ");
    expect(writeText.mock.calls[0]?.[0]).toContain("Time 01:35");
    expect(writeText.mock.calls[0]?.[0]).toContain("Heat 74/100");
    await vi.waitFor(() => expect(copyBtn.textContent).toBe("Copied Debrief"));
    document.querySelector("dialog[aria-label='Copy by hand']")!.dispatchEvent(new Event("close"));
  });

  it("Wave CM: renders live ground throttle gauge bar and gear state across flank, reverse, and immobile", async () => {
    const { cockpit } = await seated();
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      speed_kph: 50,
      max_speed_kph: 54,
      reverse_kph: 20,
      immobile: false,
    });
    await tick();
    const gauge = screen.getByLabelText("ground throttle gauge");
    expect(gauge.getAttribute("data-gear")).toBe("flank");
    expect(gauge.textContent).toContain("Flank 93%");

    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      speed_kph: -10,
      max_speed_kph: 54,
      reverse_kph: 20,
      immobile: false,
    });
    await tick();
    expect(screen.getByLabelText("ground throttle gauge").getAttribute("data-gear")).toBe("rev");
    expect(screen.getByLabelText("ground throttle gauge").textContent).toContain("Reverse 50%");
  });

  it("Wave CN: shows gunner visor rangefinder & weapon readiness bar inside PictureView when active", async () => {
    const { cockpit } = await seated();
    // Show the picture frame so PictureView mounts the visor rangefinder bar
    const toggleBtn = screen.queryByRole("button", { name: "Show the picture" });
    if (toggleBtn) {
      await fireEvent.click(toggleBtn);
      await tick();
    }
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      weapons_free: true,
      lock_designator: "BA",
      lock_range_m: 220,
    });
    await tick();
    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toContain("Ready ·");
    expect(rfBar.textContent).toContain("Lock BA · 220m");

    // Wave CO: Kinetic screen-center hitmarker & perimeter incoming damage flash on PictureView
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      notices: [
        { kind: "kill", designator: "BA" },
        { kind: "section_lost", section: "turret" },
      ],
    });
    await tick();
    expect(screen.getByLabelText("visor combat hitmarker").getAttribute("data-kind")).toBe("kill");
    expect(screen.getByLabelText("visor incoming damage flash").getAttribute("data-kind")).toBe("breach");

    // Wave CP: Ground contact filter pills surface live counts while preserving accessible names
    expect(screen.getByRole("button", { name: "All" }).textContent).toMatch(/^All \(\d+\)$/);
    expect(screen.getByRole("button", { name: "Hostiles" }).textContent).toMatch(/^Hostiles \(\d+\)$/);
    expect(screen.getByRole("button", { name: "Allies" }).textContent).toMatch(/^Allies \(\d+\)$/);
  });

  it("Wave CQ: Target Dossier renders clickable per-weapon hit-odds chips that fire that weapon", async () => {
    const { app } = await seated();
    const oddsRow = screen.getByLabelText("locked target weapon odds");
    expect(oddsRow.textContent).toContain("cannon 62%");
    expect(oddsRow.textContent).toContain("machine_gun 21%");
    await fireEvent.click(screen.getByRole("button", { name: "machine_gun 21%" }));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE machine_gun");
  });

  it("Wave CT: Target Dossier & Gunner Visor surface relative clock-face bearing callout", async () => {
    await seated();
    expect(screen.getByLabelText("locked target clock bearing").textContent).toMatch(/^\d+ o'clock$/);
    expect(screen.getByLabelText("visor target clock bearing").textContent).toMatch(/^\d+ o'clock$/);
  });

  it("Wave CU: Flanked closest threat exposes 1-click Face button emitting HEADING QUIET", async () => {
    const { app, cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    contacts[0]!["bearing_deg"] = 225;
    contacts[0]!["relative_deg"] = 135;
    contacts[0]!["range_m"] = 90;
    cockpit.applyFrame(raw);
    await tick();
    const faceBtn = screen.getByRole("button", { name: "turn front armor toward closest threat" });
    expect(faceBtn.textContent).toContain(`Face ${String(contacts[0]!["designator"])}`);
    await fireEvent.click(faceBtn);
    expect(app.helm).toHaveBeenLastCalledWith("HEADING 225 QUIET");
  });

  it("Wave CV: Gunner Visor renders live own-hull integrity, heat, and throttle vitals strip", async () => {
    await seated();
    const vitals = screen.getByLabelText("gunner visor own vitals");
    expect(vitals.textContent).toContain("Hull ");
    expect(vitals.textContent).toContain("Heat ");
  });

  it("Wave CX: Gunner Visor highlights weakest damaged armor facet when <= 50%", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const sections = raw["sections"] as Array<Record<string, unknown>>;
    const hullSec = sections.find((s) => Array.isArray(s["facets"]) && (s["facets"] as unknown[]).length > 0)!;
    const facets = hullSec["facets"] as Array<Record<string, unknown>>;
    const rear = facets.find((f) => f["id"] === "rear") ?? facets[0]!;
    rear["armor"] = 18;
    rear["armor_max"] = 100;
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor weakest armor facet").textContent).toMatch(/Weak \w+ \d+%/);
  });

  it("Wave CY: Gunner Visor surfaces live Hold Objective range & clock-face bearing pill", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["cell"] = [10, 10];
    raw["heading_deg"] = 0;
    raw["objective"] = { letter: "B", cell: [24, 10], radius_cells: 3 };
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("gunner visor objective status").textContent).toContain("Obj B · 140m · 3 o'clock");
  });

  it("Wave DA: Gunner Visor displays incoming hull breach/impact callout when struck", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["notices"] = [{ kind: "section_lost", section: "turret", text: "Turret destroyed" }];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor incoming impact callout").textContent).toContain("Breach: Turret Lost!");
  });

  it("Wave DB: Gunner Visor displays live receiver jamming & ECM status badge", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["receiver"] = { budget: 12, budget_max: 40, reach_percent: 42 };
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor ew jamming status").textContent).toBe("Jammed 42%");
  });

  it("Wave DD: Gunner Visor displays standing mind rules count and Hold Fire posture badge", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["weapons_free"] = false;
    raw["rules"] = [
      { slot: 1, rule: { action: "lock" } },
      { slot: 2, rule: { action: "fire" } },
    ];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor hold fire status").textContent).toBe("Hold Fire");
    expect(screen.getByLabelText("visor standing rules count").textContent).toBe("2 Rules");
  });

  it("Wave DE: Gunner Visor renders compact 4-quad directional armor strip (F/L/R/A)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["sections"] = [
      {
        id: "hull",
        condition: "damaged",
        internals: 80,
        internals_max: 100,
        facets: [
          { id: "front", armor: 100, armor_max: 100 },
          { id: "left", armor: 50, armor_max: 100 },
          { id: "right", armor: 80, armor_max: 100 },
          { id: "rear", armor: 20, armor_max: 100 },
        ],
      },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const quads = screen.getByLabelText("visor directional armor");
    expect(quads.textContent).toContain("F100");
    expect(quads.textContent).toContain("L50");
    expect(quads.textContent).toContain("R80");
    expect(quads.textContent).toContain("A20");
    expect(quads.querySelector('.vv-quad[data-tone="danger"]')?.textContent).toBe("A20");
  });

  it("Wave DH: Contact rows render Stale plot micro-badge when contact age_s >= 10", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    contacts[0]!["age_s"] = 14;
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText(`stale plot for ${desig}`).textContent).toBe("Stale 14s");
  });

  it("Wave DJ: Gunner Visor renders the server's score, and counts no notice (CL.16)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["notices"] = [
      { kind: "hit", designator: "BA" },
      { kind: "miss", designator: "BA" },
      { kind: "kill", designator: "BA" },
    ];
    raw["score"] = { shots: 9, hits: 5, kills: 2, text: "5/9 shots hit (55%), 2 kills" };
    cockpit.applyFrame(raw);
    await tick();
    for (const label of ["visor combat tally", "match combat tally"]) {
      expect(screen.getByLabelText(label).textContent).toBe("5/9 shots hit (55%), 2 kills");
    }
  });

  it("Wave DL: Gunner Visor rangefinder surfaces Vital! damage callout on scanned critical locked target", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["lock_designator"] = desig;
    raw["scan_tables"] = [["hull", "reactor"]];
    contacts[0]!["condition"] = { table: 0, bands: "gr", age_ms: 400 };
    contacts[0]!["fatal"] = ["reactor"];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("gunner visor rangefinder").textContent).toContain("Vital!");
  });

  it("Wave DM: Gunner Visor renders live own terrain cover badge from arena map", async () => {
    await seated();
    const cover = screen.getByLabelText("visor terrain cover");
    expect(cover.textContent?.trim().length).toBeGreaterThan(0);
  });

  it("Wave DN: Gunner Visor shows multi-weapon battery readiness counter when >1 weapons mounted", async () => {
    await seated();
    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toMatch(/\[\d+\/\d+\]/);
  });

  it("Wave DO: Gunner Visor warns Reactor Cold when offline and tags Moving on locked mobile contact", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["power"] = "off";
    raw["lock_designator"] = desig;
    contacts[0]!["moving"] = true;
    cockpit.applyFrame(raw);
    await tick();
    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toContain("Reactor Cold");
    expect(rfBar.textContent).toContain("Moving");
  });

  it("Wave DP: Gunner Visor renders Blocked warning pill when vehicle path is obstructed", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["blocked"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor path blocked").textContent).toBe("Blocked");
  });

  it("Wave DQ: Gunner Visor renders ECM Off warning pill when jamming pod is silenced", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["ecm"] = "off";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor ew jamming status").textContent).toBe("ECM Off");
  });

  it("Wave DR: Arena Map header displays Unid count and Lock designator pills", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["lock_designator"] = desig;
    raw["contacts"] = [
      { ...contacts[0]!, friendly: false, relation: "hostile", reads_dead: false },
      { ...contacts[0]!, designator: "U9", friendly: false, relation: "unknown", reads_dead: false },
    ];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("map unidentified contacts").textContent).toBe("1 Unid");
    expect(screen.getByLabelText("map locked target").textContent).toBe(`Lock ${desig}`);
  });

  it("Wave DS: Locked Target Dossier renders Scan age badge and marks >= 15s scans stale", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["lock_designator"] = desig;
    raw["scan_tables"] = [["hull", "turret"]];
    contacts[0]!["condition"] = { table: 0, bands: "gy", age_ms: 18_000 };
    cockpit.applyFrame(raw);
    await tick();
    const scanAge = screen.getByLabelText("locked target scan age");
    expect(scanAge.textContent).toBe("Scan 18s");
    expect(scanAge.getAttribute("data-stale")).toBe("true");
  });

  it("Wave DT: Contact rows render relative clock-face bearing badge alongside arc", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["heading_deg"] = 0;
    contacts[0]!["bearing_deg"] = 270;
    contacts[0]!["reads_dead"] = false;
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText(`clock bearing for ${desig}`).textContent).toBe("9 o'clock");
  });

  it("Wave DU: Gunner Visor displays active squad standing order pill", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["order"] = {
      squad: "ALPHA",
      objective: "engage",
      target: "BA",
      hold_fire: false,
      expires_in_ms: 15_000,
    };
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor standing order").textContent).toBe("Order: engage BA");
  });

  it("Wave DV: Gunner Visor renders live team force balance pill (1v2 danger / 2v1 ok)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    raw["wreck"] = false;
    raw["contacts"] = [
      { ...contacts[0]!, designator: "B1", friendly: false, relation: "hostile", reads_dead: false },
      { ...contacts[0]!, designator: "B2", friendly: false, relation: "hostile", reads_dead: false },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const balOut = screen.getByLabelText("visor force balance");
    expect(balOut.textContent).toBe("1v2");
    expect(balOut.getAttribute("data-tone")).toBe("danger");

    raw["contacts"] = [
      { ...contacts[0]!, designator: "R2", friendly: true, relation: "friend", reads_dead: false },
      { ...contacts[0]!, designator: "B1", friendly: false, relation: "hostile", reads_dead: false },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const balAdv = screen.getByLabelText("visor force balance");
    expect(balAdv.textContent).toBe("2v1");
    expect(balAdv.getAttribute("data-tone")).toBe("ok");
  });

  it("Wave DW: Volley button flags data-overheat-risk when firing all ready weapons would overheat", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const wpns = raw["weapons"] as Array<Record<string, unknown>>;
    expect(wpns.length).toBeGreaterThan(0);
    raw["heat"] = { heat: 95, max: 100, overheated: false };
    raw["weapons"] = wpns.map((w) => ({ ...w, ready: true, ready_in_ms: 0, heat_per_shot: 20 }));
    cockpit.applyFrame(raw);
    await tick();
    const volleyBtn = screen.getByRole("button", { name: "Volley" });
    expect(volleyBtn.getAttribute("data-overheat-risk")).toBe("true");

    raw["heat"] = { heat: 10, max: 100, overheated: false };
    cockpit.applyFrame(raw);
    await tick();
    expect(volleyBtn.getAttribute("data-overheat-risk")).toBeNull();
  });

  it("Wave DY: Target Dossier weapon odds chips display cycle countdown and disable Dry weapons", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const wpns = raw["weapons"] as Array<Record<string, unknown>>;
    expect(wpns.length).toBeGreaterThanOrEqual(2);
    raw["weapons"] = [
      { ...wpns[0]!, id: "cannon", ready: false, ready_in_ms: 2400, rounds: 5, rounds_max: 10, percent: 72 },
      { ...wpns[1]!, id: "machine_gun", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 20, percent: 45 },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const oddsRow = screen.getByLabelText("locked target weapon odds");
    expect(oddsRow.textContent).toContain("2.4s");
    expect(oddsRow.textContent).toContain("Dry");
    const dryBtn = screen.getByRole("button", { name: "machine_gun 21%" }) as HTMLButtonElement;
    expect(dryBtn.disabled).toBe(true);
    expect(dryBtn.getAttribute("data-dry")).toBe("true");
  });

  it("Wave DZ: Target Dossier renders 1-click Next Hostile button when another live hostile is on scope", async () => {
    const { app, cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    raw["lock_designator"] = "B1";
    raw["contacts"] = [
      { ...contacts[0]!, designator: "B1", friendly: false, relation: "hostile", reads_dead: false, range_m: 140 },
      { ...contacts[0]!, designator: "B2", friendly: false, relation: "hostile", reads_dead: false, range_m: 210 },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const nextBtn = screen.getByRole("button", { name: "next hostile target" });
    expect(nextBtn.textContent).toBe("Next Hostile (B2)");
    await fireEvent.click(nextBtn);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK B2");
  });

  it("Wave EA: Gunner Visor displays Ack Order [y/N] warning pill when a detachment order awaits response", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["detachment"] = {
      id: "7",
      revision: "1",
      term: "2",
      leader_slot: 1,
      slots: [
        { slot: 1, callsign: "R1", pilot: "Lead", controller: "player", order_prefill: "ORDER DT:7:1:2 1 " },
      ],
      all_order_prefill: "ORDER DT:7:1:2 ALL ",
      my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: null },
      wilco_command: "WILCO DT:7:1 4",
      negative_command: "NEGATIVE DT:7:1 4",
    };
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor pending detachment order").textContent).toBe("Ack Order [y/N]");
  });

  it("Wave EB: Gunner Visor displays active sealed mind profile and warns on ROM fallback", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["mind"] = {
      name: "Aegis",
      class: "II",
      active: 0,
      profiles: ["Assault", "Defend"],
      next_switch_ms: null,
      off: false,
    };
    cockpit.applyFrame(raw);
    await tick();
    const profPill = screen.getByLabelText("visor mind profile");
    expect(profPill.textContent).toBe("Mind: Assault");
    expect(profPill.getAttribute("data-tone")).toBeNull();

    raw["mind"] = {
      name: "Aegis",
      class: "0",
      active: 0,
      profiles: ["Assault"],
      next_switch_ms: null,
      off: true,
    };
    cockpit.applyFrame(raw);
    await tick();
    const romPill = screen.getByLabelText("visor mind profile");
    expect(romPill.textContent).toBe("Mind: ROM");
    expect(romPill.getAttribute("data-tone")).toBe("warn");
  });

  it("Wave EC: Gunner Visor displays active autopilot Auto-Drive and No Route status pills", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["motor"] = { goal: "B", outcome: null };
    cockpit.applyFrame(raw);
    await tick();
    const drivePill = screen.getByLabelText("visor autopilot drive status");
    expect(drivePill.textContent).toBe("Auto-Drive: B");
    expect(drivePill.getAttribute("data-tone")).toBe("ok");

    raw["motor"] = { goal: "B", outcome: "no_route" };
    cockpit.applyFrame(raw);
    await tick();
    const failPill = screen.getByLabelText("visor autopilot drive status");
    expect(failPill.textContent).toBe("No Route: B");
    expect(failPill.getAttribute("data-tone")).toBe("danger");
  });

  it("Wave ED: Gunner Visor displays non-default hull combat posture (Hold / Guard) and hides Return", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["posture"] = "hold";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor hull posture").textContent).toBe("Posture: Hold");

    raw["posture"] = "guard";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor hull posture").textContent).toBe("Posture: Guard");

    raw["posture"] = "return";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.queryByLabelText("visor hull posture")).toBeNull();
  });

  it("Wave EE: Gunner Visor displays locked target terrain cover and hides open ground", async () => {
    const { cockpit } = await seated();
    const map = json("arena_map.json");
    map["origin_cell"] = [0, 0];
    map["width"] = 4;
    map["height"] = 4;
    map["legend"] = [
      [".", "Open ground"],
      ["#", "Woods"],
    ];
    map["rows"] = [
      [[".", 4]],
      [[".", 4]],
      [[".", 2], ["#", 1], [".", 1]],
      [[".", 4]],
    ];
    cockpit.applyMap(map);

    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["cell"] = [0, 2];
    raw["lock_designator"] = desig;
    contacts[0]!["cell"] = [2, 2];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor target terrain cover").textContent).toBe("Tgt Woods");

    contacts[0]!["cell"] = [3, 2];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.queryByLabelText("visor target terrain cover")).toBeNull();
  });

  it("Wave EF: Gunner Visor warns Stale Xs when locked contact reports age_ms >= 10000 even if age_s is 0", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["lock_designator"] = desig;
    contacts[0]!["age_s"] = 0;
    contacts[0]!["age_ms"] = 14_000;
    cockpit.applyFrame(raw);
    await tick();
    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toContain("Stale 14s");
    expect(rfBar.getAttribute("data-tone")).toBe("warn");
  });

  it("Wave EG: Gunner Visor flags IMMOBILE danger state and unidentified contact badge", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["immobile"] = true;
    raw["wreck"] = false;
    raw["contacts"] = [
      {
        designator: "U1",
        relation: "unknown",
        class: "unknown",
        range_m: 240,
        bearing_deg: 45,
        cell: [10, 10],
        age_s: 0,
        age_ms: 0,
        friendly: false,
        reads_dead: false,
        moving: false,
        condition: null,
        odds: [],
      },
    ];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor unidentified contact").textContent).toBe("Unid U1 (240m)");
    const vitals = screen.getByLabelText("gunner visor own vitals");
    const immEl = vitals.querySelector('[data-immobile="true"]');
    expect(immEl).not.toBeNull();
  });

  it("Wave EH: Locked Target Dossier displays target terrain cover badge and hides open ground", async () => {
    const { cockpit } = await seated();
    const map = json("arena_map.json");
    map["origin_cell"] = [0, 0];
    map["width"] = 4;
    map["height"] = 4;
    map["legend"] = [
      [".", "Open ground"],
      ["#", "Woods"],
    ];
    map["rows"] = [
      [[".", 4]],
      [[".", 4]],
      [[".", 2], ["#", 1], [".", 1]],
      [[".", 4]],
    ];
    cockpit.applyMap(map);

    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["cell"] = [0, 2];
    raw["lock_designator"] = desig;
    contacts[0]!["cell"] = [2, 2];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("locked target terrain cover").textContent).toBe("Cover: Woods");

    contacts[0]!["cell"] = [3, 2];
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.queryByLabelText("locked target terrain cover")).toBeNull();
  });

  it("Wave EI: Locked Target Dossier offers 1-click Prev Hostile when 3+ live hostiles exist", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json");
    const baseCt = (raw["contacts"] as Array<Record<string, unknown>>)[0]!;
    raw["lock_designator"] = "B1";
    raw["contacts"] = [
      { ...baseCt, designator: "B1", friendly: false, relation: "hostile", reads_dead: false },
      { ...baseCt, designator: "B2", friendly: false, relation: "hostile", reads_dead: false },
      { ...baseCt, designator: "B3", friendly: false, relation: "hostile", reads_dead: false },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const prevBtn = screen.getByRole("button", { name: "previous hostile target" });
    expect(prevBtn.textContent).toBe("Prev Hostile (B3)");
    await fireEvent.click(prevBtn);
    expect(app.helm).toHaveBeenCalledWith("LOCK B3");
  });

  it("Wave EJ: Ground speed preset buttons highlight the currently active speed notch", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["max_speed_kph"] = 60;
    raw["reverse_kph"] = 20;
    raw["speed_kph"] = 30;
    raw["immobile"] = false;
    raw["wreck"] = false;
    cockpit.applyFrame(raw);
    await tick();
    const presetsGroup = screen.getByLabelText("mobility and heading presets");
    const activeBtns = Array.from(presetsGroup.querySelectorAll('button[aria-pressed="true"]'));
    expect(activeBtns.length).toBe(1);
    expect(activeBtns[0]!.classList.contains("active")).toBe(true);
    expect(activeBtns[0]!.getAttribute("title")).toBe("SPEED 30 QUIET");
  });

  it("Wave EK: Ground cardinal heading buttons highlight the aligned compass quadrant across 0/360 wrap", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["heading_deg"] = 355;
    cockpit.applyFrame(raw);
    await tick();
    const northBtn = screen.getByRole("button", { name: "Heading North" });
    const eastBtn = screen.getByRole("button", { name: "Heading East" });
    expect(northBtn.classList.contains("active")).toBe(true);
    expect(northBtn.getAttribute("aria-pressed")).toBe("true");
    expect(eastBtn.classList.contains("active")).toBe(false);

    raw["heading_deg"] = 94;
    cockpit.applyFrame(raw);
    await tick();
    expect(northBtn.classList.contains("active")).toBe(false);
    expect(eastBtn.classList.contains("active")).toBe(true);
    expect(eastBtn.getAttribute("aria-pressed")).toBe("true");
  });

  it("a drive to a named spot marks that spot, and Drive Hold claims no state (B-316)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    // The server's drive goal is a cell or null: The Woods, spot C of the fixture map.
    raw["motor"] = { goal: [50, 25], outcome: null };
    cockpit.applyFrame(raw);
    await tick();
    const pressedSpots = () =>
      [...document.querySelectorAll('button.legend-btn[data-kind="spot"][aria-pressed="true"]')].map(
        (b) => b.getAttribute("title"),
      );
    const offBtn = screen.getByRole("button", { name: "Drive Off" });
    expect(pressedSpots()).toEqual(["DRIVE C"]);
    expect(offBtn.getAttribute("aria-pressed")).toBe("true");
    expect(offBtn.getAttribute("data-driving")).toBe("true");
    expect(screen.getByRole("button", { name: "Drive Hold" }).hasAttribute("aria-pressed")).toBe(
      false,
    );

    raw["motor"] = { goal: null, outcome: null };
    cockpit.applyFrame(raw);
    await tick();
    expect(pressedSpots()).toEqual([]);
    expect(offBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("an immobilized hull blocks each heading and flank button and says why (B-315)", async () => {
    const { app, cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["lock_designator"] = "BA";
    raw["immobile"] = true;
    cockpit.applyFrame(raw);
    await tick();
    vi.mocked(app.helm).mockClear();
    for (const name of [
      "Face Target",
      "Flank L",
      "Flank R",
      "Break",
      "Heading North",
      "Heading East",
      "Heading South",
      "Heading West",
    ]) {
      const btn = screen.getByRole("button", { name }) as HTMLButtonElement;
      expect(btn.disabled, name).toBe(true);
      expect(btn.title, name).toBe("Drivetrain disabled");
      btn.click();
    }
    expect(app.helm).not.toHaveBeenCalled();
  });

  it("Wave EM: Ground Ambush and Assault stance buttons reflect active stealth-hold vs assault posture", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["weapons_free"] = false;
    raw["speed_kph"] = 0;
    raw["ecm"] = "off";
    cockpit.applyFrame(raw);
    await tick();
    const ambushBtn = screen.getByRole("button", { name: "Ambush" });
    const assaultBtn = screen.getByRole("button", { name: "Assault" });
    expect(ambushBtn.classList.contains("active")).toBe(true);
    expect(ambushBtn.getAttribute("aria-pressed")).toBe("true");
    expect(assaultBtn.classList.contains("active")).toBe(false);

    raw["weapons_free"] = true;
    raw["ecm"] = "on";
    cockpit.applyFrame(raw);
    await tick();
    expect(ambushBtn.classList.contains("active")).toBe(false);
    expect(assaultBtn.classList.contains("active")).toBe(true);
    expect(assaultBtn.getAttribute("aria-pressed")).toBe("true");
  });

  it("Wave EN: Gunner Visor displays Hold and Range mode badges while hiding default Skirmish", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["mode"] = "hold";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor match mode").textContent).toBe("Hold");

    raw["mode"] = "range";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("visor match mode").textContent).toBe("Range");

    raw["mode"] = "skirmish";
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.queryByLabelText("visor match mode")).toBeNull();
  });

  it("Wave EO: Gunner Visor rangefinder warns Scan Xs! when locked target damage scan is >= 15s old", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["lock_designator"] = desig;
    raw["scan_tables"] = [["hull", "turret"]];
    contacts[0]!["condition"] = { table: 0, bands: "gy", age_ms: 18_000 };
    cockpit.applyFrame(raw);
    await tick();
    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toContain("Scan 18s!");
    expect(rfBar.getAttribute("data-tone")).toBe("warn");
  });

  it("Wave EP: Target Dossier Face Target button highlights when hull is squared up within 15° of locked bearing", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    expect(contacts.length).toBeGreaterThan(0);
    const desig = String(contacts[0]!["designator"]);
    raw["wreck"] = false;
    raw["heading_deg"] = 85;
    raw["lock_designator"] = desig;
    contacts[0]!["bearing_deg"] = 90;
    cockpit.applyFrame(raw);
    await tick();
    const faceBtn = screen.getByRole("button", { name: "Face Target" });
    expect(faceBtn.classList.contains("active")).toBe(true);
    expect(faceBtn.getAttribute("aria-pressed")).toBe("true");

    raw["heading_deg"] = 180;
    cockpit.applyFrame(raw);
    await tick();
    expect(faceBtn.classList.contains("active")).toBe(false);
    expect(faceBtn.getAttribute("aria-pressed")).toBe("false");

    // Verify 0/360 wraparound alignment (355° facing 5° = 10° delta <= 15°).
    raw["heading_deg"] = 355;
    contacts[0]!["bearing_deg"] = 5;
    cockpit.applyFrame(raw);
    await tick();
    expect(faceBtn.classList.contains("active")).toBe(true);
    expect(faceBtn.getAttribute("aria-pressed")).toBe("true");
  });

  it("squad order buttons mark the leader's order from the detachment block (B-316)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    // A piloted hull's own `order` is null.
    raw["order"] = null;
    raw["detachment"] = detachmentWithOrder("SCREEN 90 degrees");
    cockpit.applyFrame(raw);
    await tick();

    const screenBtn = screen.getByRole("button", { name: "Squad Screen" });
    const withdrawBtn = screen.getByRole("button", { name: "Squad Withdraw" });
    const freeBtn = screen.getByRole("button", { name: "Squad Free" });
    expect(screenBtn.classList.contains("active")).toBe(true);
    expect(screenBtn.getAttribute("aria-pressed")).toBe("true");
    expect(withdrawBtn.classList.contains("active")).toBe(false);
    expect(freeBtn.classList.contains("active")).toBe(false);

    raw["detachment"] = detachmentWithOrder("WITHDRAW");
    cockpit.applyFrame(raw);
    await tick();
    expect(screenBtn.classList.contains("active")).toBe(false);
    expect(withdrawBtn.classList.contains("active")).toBe(true);
    expect(withdrawBtn.getAttribute("aria-pressed")).toBe("true");

    raw["detachment"] = detachmentWithOrder("ADVANCE 14,18");
    cockpit.applyFrame(raw);
    await tick();
    expect(withdrawBtn.classList.contains("active")).toBe(false);
    expect(
      screen.getByRole("button", { name: /^Squad Advance/ }).getAttribute("aria-pressed"),
    ).toBe("true");

    raw["detachment"] = detachmentWithOrder(null);
    cockpit.applyFrame(raw);
    await tick();
    expect(
      document.querySelectorAll('.squad-tactics-bar button[aria-pressed="true"][title^="ORDER"]'),
    ).toHaveLength(0);
  });

  it("Wave ER: Ground combat event flash supports All / Hits / Incoming / Alerts category filter tabs", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["notices"] = [
      { kind: "hit", designator: "B1", section: "hull", spent: false },
      { kind: "struck", section: "turret" },
      { kind: "refused", order: "fire", refusal: "no line of sight" },
    ];
    cockpit.applyFrame(raw);
    await tick();

    const filterGroup = screen.getByRole("group", { name: "filter combat events" });
    const flash = screen.getByLabelText("combat event flash");
    expect(flash.textContent).toContain("B1 (hull)");
    expect(flash.textContent).toContain("Struck (turret)");
    expect(flash.textContent).toContain("no line of sight");

    const incomingBtn = Array.from(filterGroup.querySelectorAll("button")).find((b) =>
      b.textContent?.startsWith("Incoming"),
    )!;
    await fireEvent.click(incomingBtn);
    await tick();
    expect(incomingBtn.classList.contains("active")).toBe(true);
    expect(flash.textContent).toContain("Struck (turret)");
    expect(flash.textContent).not.toContain("B1 (hull)");
    expect(flash.textContent).not.toContain("no line of sight");

    const hitsBtn = Array.from(filterGroup.querySelectorAll("button")).find((b) =>
      b.textContent?.startsWith("Hits"),
    )!;
    await fireEvent.click(hitsBtn);
    await tick();
    expect(hitsBtn.classList.contains("active")).toBe(true);
    expect(flash.textContent).toContain("B1 (hull)");
    expect(flash.textContent).not.toContain("Struck (turret)");
  });

  it("Wave ES: Weapons-free quick odds presets (40%/60%/80%) re-send the armed FIRE rule and highlight active preset", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json");
    cockpit.applyFrame(raw);
    await tick();
    const helmSpy = vi.spyOn(app, "helm");

    const presetGroup = screen.getByRole("group", { name: "weapons free odds presets" });
    const btn60 = Array.from(presetGroup.querySelectorAll("button")).find((b) => b.textContent === "60%")!;
    const btn80 = Array.from(presetGroup.querySelectorAll("button")).find((b) => b.textContent === "80%")!;
    expect(btn60.classList.contains("active")).toBe(true);
    expect(btn80.classList.contains("active")).toBe(false);

    await fireEvent.click(btn80);
    await tick();
    expect(helmSpy).toHaveBeenLastCalledWith("FIRE ALL WHEN odds >= 80 AND target = best_hostile");
    expect(btn80.classList.contains("active")).toBe(true);
    expect(btn80.getAttribute("aria-pressed")).toBe("true");
    expect(btn60.classList.contains("active")).toBe(false);
  });

  it("Wave EU: Target Dossier Flank L, Flank R, and Break buttons highlight active hull aspect relative to locked target", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const desig = String(contacts[0]!["designator"]);
    raw["wreck"] = false;
    raw["lock_designator"] = desig;
    contacts[0]!["bearing_deg"] = 90;

    raw["heading_deg"] = 45;
    cockpit.applyFrame(raw);
    await tick();
    const flkL = screen.getByRole("button", { name: "Flank L" });
    const flkR = screen.getByRole("button", { name: "Flank R" });
    const brk = screen.getByRole("button", { name: "Break" });
    expect(flkL.classList.contains("active")).toBe(true);
    expect(flkL.getAttribute("aria-pressed")).toBe("true");
    expect(flkR.classList.contains("active")).toBe(false);
    expect(brk.classList.contains("active")).toBe(false);

    raw["heading_deg"] = 135;
    cockpit.applyFrame(raw);
    await tick();
    expect(flkR.classList.contains("active")).toBe(true);
    expect(flkL.classList.contains("active")).toBe(false);

    raw["heading_deg"] = 270;
    cockpit.applyFrame(raw);
    await tick();
    expect(brk.classList.contains("active")).toBe(true);
    expect(brk.getAttribute("aria-pressed")).toBe("true");
    expect(flkR.classList.contains("active")).toBe(false);
  });

  it("Wave EV: Target Dossier Angle Armor button highlights when hull is angled to shield weak front armor", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const desig = String(contacts[0]!["designator"]);
    raw["wreck"] = false;
    raw["lock_designator"] = desig;
    contacts[0]!["bearing_deg"] = 90;
    raw["sections"] = [
      {
        id: "hull",
        condition: "damaged",
        internals: 100,
        internals_max: 100,
        facets: [
          { id: "front", armor: 20, armor_max: 100 },
          { id: "left", armor: 90, armor_max: 100 },
          { id: "right", armor: 60, armor_max: 100 },
        ],
      },
    ];
    raw["heading_deg"] = 148;
    cockpit.applyFrame(raw);
    await tick();

    const angleBtn = screen.getByRole("button", { name: "Angle Left" });
    expect(angleBtn.classList.contains("active")).toBe(true);
    expect(angleBtn.getAttribute("aria-pressed")).toBe("true");

    raw["heading_deg"] = 90;
    cockpit.applyFrame(raw);
    await tick();
    expect(angleBtn.classList.contains("active")).toBe(false);
    expect(angleBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave EW: Detachment WILCO/NEGATIVE buttons reflect acknowledged response with active & disabled state", async () => {
    const { cockpit } = await seated();
    cockpit.applyFrame({
      ...json("cockpit_frame.json"),
      detachment: {
        id: "7",
        revision: "8",
        term: "9",
        leader_slot: 2,
        slots: [
          { slot: 1, callsign: "RA", pilot: null, controller: "automated", order_prefill: "ORDER DT:7:8:9 1 " },
          { slot: 2, callsign: "RB", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:7:8:9 2 " },
        ],
        all_order_prefill: "ORDER DT:7:8:9 ALL ",
        my_order: { sequence: "10", from: "Aster", objective: "hold", response: "wilco" },
        wilco_command: "WILCO DT:7:8 10",
        negative_command: "NEGATIVE DT:7:8 10",
      },
    });
    await tick();

    const wilcoBtn = screen.getByRole("button", { name: "WILCO" }) as HTMLButtonElement;
    const negBtn = screen.getByRole("button", { name: "NEGATIVE" }) as HTMLButtonElement;
    expect(wilcoBtn.classList.contains("active")).toBe(true);
    expect(wilcoBtn.getAttribute("aria-pressed")).toBe("true");
    expect(wilcoBtn.disabled).toBe(true);
    expect(negBtn.classList.contains("active")).toBe(false);
    expect(negBtn.disabled).toBe(false);
  });

  it("Wave EX: Volley button tracks data-ready-count and disables when zero weapons are ready", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const wpns = raw["weapons"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    raw["weapons"] = wpns.map((w, idx) => ({
      ...w,
      ready: idx === 0,
      ready_in_ms: idx === 0 ? 0 : 3000,
    }));
    cockpit.applyFrame(raw);
    await tick();
    const volleyBtn = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyBtn.getAttribute("data-ready-count")).toBe("1");
    expect(volleyBtn.disabled).toBe(false);

    raw["weapons"] = wpns.map((w) => ({ ...w, ready: false, ready_in_ms: 4000 }));
    cockpit.applyFrame(raw);
    await tick();
    expect(volleyBtn.getAttribute("data-ready-count")).toBe("0");
    expect(volleyBtn.disabled).toBe(true);
  });

  it("Wave EZ: Stop button reflects halted active state and disables when immobile or wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["immobile"] = false;
    raw["speed_kph"] = 0;
    cockpit.applyFrame(raw);
    await tick();
    const stopBtn = screen.getByRole("button", { name: "Stop" }) as HTMLButtonElement;
    expect(stopBtn.classList.contains("active")).toBe(true);
    expect(stopBtn.getAttribute("aria-pressed")).toBe("true");
    expect(stopBtn.disabled).toBe(false);

    raw["speed_kph"] = 24;
    cockpit.applyFrame(raw);
    await tick();
    expect(stopBtn.classList.contains("active")).toBe(false);
    expect(stopBtn.getAttribute("aria-pressed")).toBe("false");

    raw["immobile"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(stopBtn.disabled).toBe(true);
  });

  it("Wave FA: decodes wire [x, y] motor goal and highlights Intercept button while driving to locked target cell", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const firstContact = contacts[0]!;
    const targetCell = firstContact["cell"] as [number, number];
    raw["wreck"] = false;
    raw["immobile"] = false;
    raw["lock"] = firstContact["designator"];
    raw["motor"] = { goal: [targetCell[0], targetCell[1]], outcome: null };
    cockpit.applyFrame(raw);
    await tick();

    const interceptBtn = screen.getByRole("button", { name: "Intercept" }) as HTMLButtonElement;
    expect(interceptBtn.classList.contains("active")).toBe(true);
    expect(interceptBtn.getAttribute("aria-pressed")).toBe("true");

    raw["motor"] = { goal: [targetCell[0] + 5, targetCell[1] + 5], outcome: null };
    cockpit.applyFrame(raw);
    await tick();
    expect(interceptBtn.classList.contains("active")).toBe(false);
    expect(interceptBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave FB: highlights the recommended best weapon row and renders Best telemetry pill", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const firstContact = contacts[0]!;
    raw["wreck"] = false;
    raw["lock"] = firstContact["designator"];
    cockpit.applyFrame(raw);
    await tick();

    const bestPill = screen.getByLabelText(/^recommended best weapon /);
    expect(bestPill.textContent).toBe("Best");
    const bestWeaponId = bestPill.getAttribute("aria-label")!.replace("recommended best weapon ", "");
    const bestRow = document.querySelector(`.weapon-btn[data-best="true"]`);
    expect(bestRow).not.toBeNull();
    expect(bestRow?.getAttribute("title")).toBe(`FIRE ${bestWeaponId}`);
  });

  it("Wave FC: renders sensor receiver jamming banner with warn/critical tones when ECM degrades receiver", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["receiver"] = { budget: 24, budget_max: 40, reach_percent: 60 };
    cockpit.applyFrame(raw);
    await tick();

    const jamBanner = screen.getByLabelText("sensor receiver jamming");
    expect(jamBanner.getAttribute("data-tone")).toBe("warn");
    expect(jamBanner.textContent).toContain("Receiver Jammed · 60% reach");
    expect(jamBanner.textContent).toContain("24/40");

    raw["receiver"] = { budget: 12, budget_max: 40, reach_percent: 30 };
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.getByLabelText("sensor receiver jamming").getAttribute("data-tone")).toBe("critical");

    raw["receiver"] = null;
    cockpit.applyFrame(raw);
    await tick();
    expect(screen.queryByLabelText("sensor receiver jamming")).toBeNull();
  });

  it("Wave FD: highlights Drive Obj button while autopilot is driving to the hold objective cell", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["immobile"] = false;
    raw["cell"] = [10, 10];
    raw["objective"] = { cell: [30, 10], letter: "A", radius_cells: 4 };
    raw["motor"] = { goal: [30, 10], outcome: null };
    cockpit.applyFrame(raw);
    await tick();

    const driveObjBtn = screen.getByRole("button", { name: "Drive Obj" }) as HTMLButtonElement;
    expect(driveObjBtn.classList.contains("active")).toBe(true);
    expect(driveObjBtn.getAttribute("aria-pressed")).toBe("true");

    raw["motor"] = { goal: [12, 12], outcome: null };
    cockpit.applyFrame(raw);
    await tick();
    expect(driveObjBtn.classList.contains("active")).toBe(false);
    expect(driveObjBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave FE: disables speed slider when immobile/wrecked and disables hull posture buttons when wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["immobile"] = true;
    cockpit.applyFrame(raw);
    await tick();

    const slider = screen.getByLabelText("speed slider") as HTMLInputElement;
    expect(slider.disabled).toBe(true);

    raw["wreck"] = true;
    raw["posture"] = "guard";
    cockpit.applyFrame(raw);
    await tick();
    expect(slider.disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Guard" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Return" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave FF: disables dry weapon rows and disables EMCON/Auto-target/Arm when wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const wpns = raw["weapons"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    raw["ecm"] = "on";
    raw["weapons"] = wpns.map((w, idx) => ({
      ...w,
      rounds: idx === 0 ? 0 : 12,
      rounds_max: 20,
    }));
    cockpit.applyFrame(raw);
    await tick();

    const wBtns = [...document.querySelectorAll("button.weapon-btn")] as HTMLButtonElement[];
    expect(wBtns[0]?.disabled).toBe(true);
    expect(wBtns[1]?.disabled).toBe(false);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect((screen.getByRole("button", { name: "EMCON" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Auto-target" }) as HTMLButtonElement).disabled).toBe(true);
    expect(wBtns[1]?.disabled).toBe(true);
  });

  it("Wave FG: highlights Lock Best when already locked and disables scan on destroyed contacts", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    raw["contacts"] = contacts.map((c, idx) =>
      idx === 1 ? { ...c, reads_dead: true } : c,
    );
    cockpit.applyFrame(raw);
    await tick();

    const lockBestBtn = screen.getByRole("button", { name: /^Lock Best \(/i }) as HTMLButtonElement;
    expect(lockBestBtn.classList.contains("active")).toBe(true);
    expect(lockBestBtn.getAttribute("aria-pressed")).toBe("true");

    const scanBtns = [...document.querySelectorAll("button.scanbtn")] as HTMLButtonElement[];
    const deadContact = contacts[1]!;
    const deadScan = scanBtns.find((b) => b.title === "Target destroyed");
    expect(deadContact).toBeDefined();
    expect(deadScan).toBeDefined();
    expect(deadScan?.disabled).toBe(true);
  });

  it("Wave FI: disables Target Dossier Scan Lock when locked target is destroyed or own hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    cockpit.applyFrame(raw);
    await tick();

    const scanLockBtn = screen.getByRole("button", { name: "Scan Lock" }) as HTMLButtonElement;
    expect(scanLockBtn.disabled).toBe(false);

    // Locked target destroyed disables Scan Lock
    raw["contacts"] = contacts.map((c) =>
      c["designator"] === raw["lock_designator"] ? { ...c, reads_dead: true } : c,
    );
    cockpit.applyFrame(raw);
    await tick();
    expect(scanLockBtn.disabled).toBe(true);

    // Live target while own hull is wrecked also disables Scan Lock
    raw["contacts"] = contacts;
    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(scanLockBtn.disabled).toBe(true);
  });

  it("Wave FJ: disables weapons-free rule controls and standing rule pills when hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["rules"] = [{ slot: 1, rule: { action: "lock" } }];
    cockpit.applyFrame(raw);
    await tick();

    const wfToggle = screen.getByLabelText("weapons free toggle") as HTMLButtonElement;
    const wfSelect = screen.getByLabelText("weapons free weapon") as HTMLSelectElement;
    const wfSlider = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    const clearRules = screen.getByRole("button", { name: "Clear All Rules" }) as HTMLButtonElement;
    expect(wfToggle.disabled).toBe(false);
    expect(wfSelect.disabled).toBe(false);
    expect(wfSlider.disabled).toBe(false);
    expect(clearRules.disabled).toBe(false);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(wfToggle.disabled).toBe(true);
    expect(wfSelect.disabled).toBe(true);
    expect(wfSlider.disabled).toBe(true);
    expect(clearRules.disabled).toBe(true);
    const presetButtons = [
      ...screen.getByRole("group", { name: "weapons free odds presets" }).querySelectorAll("button"),
    ] as HTMLButtonElement[];
    expect(presetButtons.length).toBe(3);
    expect(presetButtons.every((b) => b.disabled)).toBe(true);
  });

  it("Wave FK: disables ground tactical advisory action buttons when own hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["lock_designator"] = "B9";
    raw["contacts"] = [
      {
        designator: "B1",
        relation: "hostile",
        range_m: 140,
        bearing_deg: 90,
        aspect: "rear",
        condition: { table: 0, bands: "gyrd", age_ms: 400 },
        cell: [20, 20],
        moving: false,
      },
      {
        designator: "U2",
        relation: "unknown",
        range_m: 220,
        bearing_deg: 120,
        cell: [22, 22],
        moving: false,
      },
    ];
    cockpit.applyFrame(raw);
    await tick();

    const threatBtn = screen.getByLabelText("closest hostile threat advisory") as HTMLButtonElement;
    const rearBtn = screen.getByLabelText("exposed rear armor target opportunity") as HTMLButtonElement;
    const crippledBtn = screen.getByLabelText("crippled target finish opportunity") as HTMLButtonElement;
    expect(threatBtn.disabled).toBe(false);
    expect(rearBtn.disabled).toBe(false);
    expect(crippledBtn.disabled).toBe(false);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(threatBtn.disabled).toBe(true);
    expect(rearBtn.disabled).toBe(true);
    expect(crippledBtn.disabled).toBe(true);
  });

  it("Wave FL: disables Picture header weapons-free controls when own hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    cockpit.applyFrame(raw);
    await tick();

    const picWf = screen.getByLabelText("picture weapons free controls");
    const picWfBtn = picWf.querySelector("button.wf-btn") as HTMLButtonElement;
    const picWfSel = screen.getByLabelText("picture auto-fire weapon") as HTMLSelectElement;
    const picWfSlider = screen.getByLabelText("picture auto-fire odds") as HTMLInputElement;
    expect(picWfBtn.disabled).toBe(false);
    expect(picWfSel.disabled).toBe(false);
    expect(picWfSlider.disabled).toBe(false);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(picWfBtn.disabled).toBe(true);
    expect(picWfSel.disabled).toBe(true);
    expect(picWfSlider.disabled).toBe(true);

    // Wave FM: Ground wreck debrief Copy Debrief button toggles aria-pressed and active class
    const copyDebriefBtn = screen.getByLabelText("copy ground combat debrief") as HTMLButtonElement;
    expect(copyDebriefBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(copyDebriefBtn);
    await tick();
    expect(copyDebriefBtn.getAttribute("aria-pressed")).toBe("true");
    expect(copyDebriefBtn.classList.contains("active")).toBe(true);
  });

  it("Wave FN: disables ground tactical map zoom buttons at min and max zoom bounds", async () => {
    await seated();
    const zin = zoomButton("zoom in") as HTMLButtonElement;
    const zout = zoomButton("zoom out") as HTMLButtonElement;
    expect(zin.disabled).toBe(false);
    expect(zout.disabled).toBe(false);
    // Step all the way in to min cells
    for (let i = 0; i < 6 && !zin.disabled; i++) {
      await fireEvent.click(zin);
      await tick();
    }
    expect(zin.disabled).toBe(true);
    expect(zout.disabled).toBe(false);
    // Step all the way out to max cells
    for (let i = 0; i < 8 && !zout.disabled; i++) {
      await fireEvent.click(zout);
      await tick();
    }
    expect(zout.disabled).toBe(true);
    expect(zin.disabled).toBe(false);
  });

  it("Wave FQ: ignores Tab hostile target cycling when own hull is wrecked", async () => {
    const { app, cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();

    vi.mocked(app.focusComposer).mockClear();
    await fireEvent.keyDown(window, { key: "Tab" });
    expect(app.focusComposer).not.toHaveBeenCalled();
  });

  it("Wave FR: guards arena map clicks, double-clicks, and legend buttons when wrecked or immobile", async () => {
    const { app, cockpit } = await seated();
    const canvas = document.querySelector("canvas")!;

    // Immobile but alive: double-click drive is suppressed and DRIVE legend buttons disable, while LOCK remains active
    const immRaw = json("cockpit_frame.json");
    immRaw["wreck"] = false;
    immRaw["immobile"] = true;
    cockpit.applyFrame(immRaw);
    await tick();

    vi.mocked(app.helm).mockClear();
    await fireEvent.dblClick(canvas, { clientX: 60 * 5 + 2, clientY: (64 - 1 - 40) * 5 + 2 });
    expect(app.helm).not.toHaveBeenCalled();
    const driveLegendBtn = [...document.querySelectorAll("button.legend-btn")].find((b) =>
      b.getAttribute("title")?.startsWith("DRIVE "),
    ) as HTMLButtonElement | undefined;
    const lockLegendBtn = [...document.querySelectorAll("button.legend-btn")].find((b) =>
      b.getAttribute("title")?.startsWith("LOCK "),
    ) as HTMLButtonElement | undefined;
    expect(driveLegendBtn?.disabled).toBe(true);
    expect(lockLegendBtn?.disabled).toBe(false);

    // Wrecked: map click-to-lock, double-click drive, and all legend buttons are disabled
    const wrkRaw = json("cockpit_frame.json");
    wrkRaw["wreck"] = true;
    cockpit.applyFrame(wrkRaw);
    await tick();

    vi.mocked(app.helm).mockClear();
    await fireEvent.click(canvas, { clientX: 182, clientY: 247 });
    await fireEvent.dblClick(canvas, { clientX: 60 * 5 + 2, clientY: (64 - 1 - 40) * 5 + 2 });
    expect(app.helm).not.toHaveBeenCalled();
    const allLegendBtns = [...document.querySelectorAll("button.legend-btn")] as HTMLButtonElement[];
    expect(allLegendBtns.length).toBeGreaterThan(0);
    expect(allLegendBtns.every((b) => b.disabled)).toBe(true);
  });

  it("Wave FS: disables Locked Target Dossier Prev/Next Hostile buttons when own hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["lock"] = { designator: "BA", range_m: 180, bearing_deg: 45, hit_percent: 65 };
    raw["contacts"] = [
      { designator: "BA", kind: "tank", relation: "hostile", cell: [36, 14], range_m: 180, bearing_deg: 45 },
      { designator: "B2", kind: "tank", relation: "hostile", cell: [40, 20], range_m: 220, bearing_deg: 60 },
      { designator: "B3", kind: "tank", relation: "hostile", cell: [44, 24], range_m: 260, bearing_deg: 75 },
    ];
    cockpit.applyFrame(raw);
    await tick();
    const prevBtn = screen.getByLabelText("previous hostile target") as HTMLButtonElement;
    const nextBtn = screen.getByLabelText("next hostile target") as HTMLButtonElement;
    expect(prevBtn.disabled).toBe(false);
    expect(nextBtn.disabled).toBe(false);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect(prevBtn.disabled).toBe(true);
    expect(nextBtn.disabled).toBe(true);
  });

  it("Wave FT: exposes contact lock pressed state, weapon arm pressed state, and disables dead/wreck contact & mind profile buttons", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    raw["lock_designator"] = contacts[0]!["designator"];
    raw["contacts"] = contacts.map((c, idx) =>
      idx === 1 ? { ...c, reads_dead: true } : c,
    );
    raw["mind"] = {
      name: "Vanguard",
      profile: "default",
      profiles: ["default", "hunter"],
      state: "active",
      tempo: 1,
    };
    cockpit.applyFrame(raw);
    await tick();

    const desigBtns = [...document.querySelectorAll("button.desig")] as HTMLButtonElement[];
    expect(desigBtns[0]!.getAttribute("aria-pressed")).toBe("true");
    expect(desigBtns[0]!.disabled).toBe(false);
    expect(desigBtns[1]!.disabled).toBe(true);
    const armBtns = [...document.querySelectorAll("button.arm-btn")] as HTMLButtonElement[];
    expect(armBtns.length).toBeGreaterThan(0);
    expect(armBtns[0]!.getAttribute("aria-pressed")).toMatch(/^(true|false)$/);
    const profBtns = [...document.querySelectorAll("button.profile")] as HTMLButtonElement[];
    expect(profBtns.length).toBeGreaterThan(0);
    expect(profBtns.every((b) => !b.disabled)).toBe(true);

    raw["wreck"] = true;
    cockpit.applyFrame(raw);
    await tick();
    const wreckedDesigs = [...document.querySelectorAll("button.desig")] as HTMLButtonElement[];
    const wreckedProfs = [...document.querySelectorAll("button.profile")] as HTMLButtonElement[];
    expect(wreckedDesigs.every((b) => b.disabled)).toBe(true);
    expect(wreckedProfs.every((b) => b.disabled)).toBe(true);
  });

  it("Wave FU: exposes aria-pressed on ground contact filter tabs, sort toggle, and Drive Off button", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["motor"] = { goal: "A", outcome: null };
    cockpit.applyFrame(raw);
    await tick();

    const allTab = screen.getByRole("button", { name: "All" }) as HTMLButtonElement;
    const hostileTab = screen.getByRole("button", { name: "Hostiles" }) as HTMLButtonElement;
    const sortBtn = screen.getByRole("button", { name: /^Sort:/i }) as HTMLButtonElement;
    const driveOffBtn = screen.getByRole("button", { name: "Drive Off" }) as HTMLButtonElement;
    expect(allTab.getAttribute("aria-pressed")).toBe("true");
    expect(hostileTab.getAttribute("aria-pressed")).toBe("false");
    expect(sortBtn.getAttribute("aria-pressed")).toBe("false");
    expect(driveOffBtn.getAttribute("aria-pressed")).toBe("true");

    await fireEvent.click(hostileTab);
    await fireEvent.click(sortBtn);
    await tick();
    expect(hostileTab.getAttribute("aria-pressed")).toBe("true");
    expect(allTab.getAttribute("aria-pressed")).toBe("false");
    expect(sortBtn.getAttribute("aria-pressed")).toBe("true");
  });

  it("Wave FV: surfaces Wreck in gunner visor rangefinder for dead locked target and aria-expanded on picture toggle", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    raw["wreck"] = false;
    raw["lock_designator"] = contacts[0]!["designator"];
    raw["contacts"] = contacts.map((c, idx) =>
      idx === 0 ? { ...c, reads_dead: true } : c,
    );
    cockpit.applyFrame(raw);
    await tick();

    const rfBar = screen.getByLabelText("gunner visor rangefinder");
    expect(rfBar.textContent).toContain("Wreck");
    const picToggle = screen.getByRole("button", { name: /the picture$/i });
    expect(picToggle.getAttribute("aria-expanded")).toMatch(/^(true|false)$/);
  });

  it("Wave FW: guards ground combat bottom action bar slots when wrecked, immobile, or dry ammo", async () => {
    const { cockpit } = await seated();

    // Immobile but alive: All Stop disables while Fire Main stays enabled
    const immRaw = json("cockpit_frame.json");
    immRaw["wreck"] = false;
    immRaw["immobile"] = true;
    cockpit.applyFrame(immRaw);
    await tick();
    const actionBar = screen.getByLabelText("ground combat action bar");
    const slotsImm = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    const stopSlot = slotsImm.find((b) => b.textContent?.includes("All Stop"));
    const fireSlot = slotsImm.find((b) => b.textContent?.includes("Fire Main"));
    expect(stopSlot?.disabled).toBe(true);
    expect(fireSlot?.disabled).toBe(false);

    // Dry weapons: Fire Main & Fire All disable with Dry badge
    const dryRaw = json("cockpit_frame.json");
    dryRaw["wreck"] = false;
    dryRaw["weapons"] = (dryRaw["weapons"] as Array<Record<string, unknown>>).map((w) => ({
      ...w,
      rounds: 0,
      rounds_max: 6,
    }));
    cockpit.applyFrame(dryRaw);
    await tick();
    const slotsDry = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    const dryMain = slotsDry.find((b) => b.textContent?.includes("Fire Main"));
    const dryAll = slotsDry.find((b) => b.textContent?.includes("Fire All"));
    expect(dryMain?.disabled).toBe(true);
    expect(dryMain?.textContent).toContain("Dry");
    expect(dryAll?.disabled).toBe(true);

    // Wrecked: slots 1-7 disable, slot 8 Exit Pod stays enabled, focus shows Hull Wrecked
    const wrkRaw = json("cockpit_frame.json");
    wrkRaw["wreck"] = true;
    cockpit.applyFrame(wrkRaw);
    await tick();
    expect(actionBar.textContent).toContain("Hull Wrecked · [8] Exit Pod");
    const slotsWrk = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    expect(slotsWrk.slice(0, 7).every((b) => b.disabled)).toBe(true);
    expect(slotsWrk[7]?.disabled).toBe(false);
  });

  it("Wave GA: disables pending detachment Ack Wilco and Decline Order buttons when hull is wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = true;
    raw["detachment"] = {
      id: "7",
      revision: "1",
      term: "2",
      leader_slot: 1,
      slots: [
        { slot: 1, callsign: "R1", pilot: "Lead", controller: "player", order_prefill: "ORDER DT:7:1:2 1 " },
      ],
      all_order_prefill: "ORDER DT:7:1:2 ALL ",
      my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: null },
      wilco_command: "WILCO DT:7:1 4",
      negative_command: "NEGATIVE DT:7:1 4",
    };
    cockpit.applyFrame(raw);
    await tick();
    const wilcoBtn = screen.getByRole("button", { name: "Ack Wilco" }) as HTMLButtonElement;
    const declineBtn = screen.getByRole("button", { name: "Decline Order" }) as HTMLButtonElement;
    expect(wilcoBtn.disabled).toBe(true);
    expect(declineBtn.disabled).toBe(true);
  });

  it("Wave GH: disables squad orders, target Squad Engage, and detachment action buttons when wrecked", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = true;
    raw["detachment"] = {
      id: "7",
      revision: "1",
      term: "2",
      leader_slot: 1,
      slots: [
        { slot: 1, callsign: "R1", pilot: "Lead", controller: "player", order_prefill: "ORDER DT:7:1:2 1 " },
      ],
      all_order_prefill: "ORDER DT:7:1:2 ALL ",
      my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: null },
      wilco_command: "WILCO DT:7:1 4",
      negative_command: "NEGATIVE DT:7:1 4",
    };
    cockpit.applyFrame(raw);
    await tick();

    for (const name of [
      "Squad Free",
      "Squad Hold",
      "Squad Screen",
      "Squad Withdraw",
      "Squad Support",
      "Squad Release",
      "Order ALL",
      "Order 1",
      "WILCO",
      "NEGATIVE",
    ]) {
      const btn = screen.getByRole("button", { name }) as HTMLButtonElement;
      expect(btn.disabled, `${name} should disable when wrecked`).toBe(true);
    }
    const sqEng = screen.queryByRole("button", { name: "Squad Engage" }) as HTMLButtonElement | null;
    if (sqEng) expect(sqEng.disabled).toBe(true);
  });

  it("Wave GL: Keys ? legend documents full Ground Combat helm, fire, sensor, and detachment shortcuts", async () => {
    await seated();
    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    const card = screen.getByLabelText("ground combat keyboard controls").textContent ?? "";
    expect(card).toContain("All Stop");
    expect(card).toContain("Fire Volley");
    expect(card).toContain("Fire Gate / Auto-Fire");
    expect(card).toContain("Scan / EMCON / Auto-Lock");
    expect(card).toContain("Detachment Orders");
    expect(card).toContain("Wilco / Negative");
  });

  it("Wave GN: map legend highlights active waypoint and locked contact, and immobile disables Drive Hold / Hold Here", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = false;
    raw["immobile"] = false;
    raw["lock_designator"] = "BA";
    raw["motor"] = { goal: [25, 3], outcome: null }; // The Ford, spot A
    cockpit.applyFrame(raw);
    await tick();

    const legendBtns = [...document.querySelectorAll("button.legend-btn")] as HTMLButtonElement[];
    const spotA = legendBtns.find((b) => b.title === "DRIVE A");
    const lockBA = legendBtns.find((b) => b.title === "LOCK BA");
    expect(spotA?.classList.contains("active")).toBe(true);
    expect(spotA?.getAttribute("aria-pressed")).toBe("true");
    expect(lockBA?.classList.contains("active")).toBe(true);
    expect(lockBA?.getAttribute("aria-pressed")).toBe("true");
    expect((screen.getByRole("button", { name: "Drive Hold" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Hold Here" }) as HTMLButtonElement).disabled).toBe(false);

    // Mobility-killed (immobile: true): Drive Hold and Hold Here disable cleanly
    raw["immobile"] = true;
    cockpit.applyFrame(raw);
    await tick();
    expect((screen.getByRole("button", { name: "Drive Hold" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Hold Here" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave GS: target dossier prefers ready secondary over cycling primary and disables Fire Best / Fire Locked when all weapons cycle or run dry", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;

    // 1. Cannon cycling (62%) vs ready coax machine_gun in range (21%): dossier recommends ready machine_gun
    cockpit.applyFrame({
      ...raw,
      lock_range_m: 300,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: false, ready_in_ms: 3400, rounds: 14, rounds_max: 20, percent: 62, bands_cm: [100_000, 300_000] },
        { ...weapons[1]!, id: "machine_gun", ready: true, ready_in_ms: 0, rounds: 380, rounds_max: 500, percent: 21, bands_cm: [40_000] },
      ],
    });
    await tick();
    const fireMg = screen.getByRole("button", { name: "Fire machine_gun" }) as HTMLButtonElement;
    expect(fireMg.disabled).toBe(false);
    expect(fireMg.getAttribute("data-ready")).toBe("true");
    await fireEvent.click(fireMg);
    expect(app.helm).toHaveBeenLastCalledWith("FIRE machine_gun");

    // 2. All weapons cycling: Fire Best and Fire Locked both disable cleanly
    cockpit.applyFrame({
      ...raw,
      lock_range_m: 300,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: false, ready_in_ms: 3400, rounds: 14, rounds_max: 20, percent: 62, bands_cm: [100_000, 300_000] },
        { ...weapons[1]!, id: "machine_gun", ready: false, ready_in_ms: 1200, rounds: 380, rounds_max: 500, percent: 21, bands_cm: [40_000] },
      ],
    });
    await tick();
    const fireCannon = screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement;
    const fireLocked = screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement;
    expect(fireCannon.disabled).toBe(true);
    expect(fireCannon.getAttribute("data-ready")).toBe("false");
    expect(fireLocked.disabled).toBe(true);
    expect(fireLocked.title).toBe("All weapons cycling");

    // 3. All weapons dry: Fire Locked disables with ammo message and no dry Fire Best button is resurrected
    cockpit.applyFrame({
      ...raw,
      lock_range_m: 300,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 20, percent: 62, bands_cm: [100_000, 300_000] },
        { ...weapons[1]!, id: "machine_gun", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 500, percent: 21, bands_cm: [40_000] },
      ],
    });
    await tick();
    expect(screen.queryByRole("button", { name: "Fire cannon" })).toBeNull();
    expect(fireLocked.disabled).toBe(true);
    expect(fireLocked.title).toBe("All weapons out of ammo");
  });

  it("Wave GY: bottom action bar, status cue, Volley, and Intercept honor zero-ready, dry-primary, and locked-wreck guards", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const actionBar = screen.getByLabelText("ground combat action bar");

    // 1. Dry slot 0 (even with ready:true) + ready slot 1: Fire Main stays enabled with Ready badge and Fire All shows 1/2
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 20 },
        { ...weapons[1]!, id: "machine_gun", ready: true, ready_in_ms: 0, rounds: 300, rounds_max: 500 },
      ],
    });
    await tick();
    const slotsMixed = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    const fireMainMixed = slotsMixed.find((b) => b.textContent?.includes("Fire Main"));
    const fireAllMixed = slotsMixed.find((b) => b.textContent?.includes("Fire All"));
    expect(fireMainMixed?.disabled).toBe(false);
    expect(fireMainMixed?.textContent).toContain("Ready");
    expect(fireAllMixed?.disabled).toBe(false);
    expect(fireAllMixed?.textContent).toContain("1/2");

    // 2. All weapons cycling: Fire Main and Fire All both disable on bottom action bar
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: false, ready_in_ms: 3400, rounds: 10, rounds_max: 20 },
        { ...weapons[1]!, id: "machine_gun", ready: false, ready_in_ms: 1400, rounds: 300, rounds_max: 500 },
      ],
    });
    await tick();
    const slotsCyc = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    const fireMainCyc = slotsCyc.find((b) => b.textContent?.includes("Fire Main"));
    const fireAllCyc = slotsCyc.find((b) => b.textContent?.includes("Fire All"));
    expect(fireMainCyc?.disabled).toBe(true);
    expect(fireMainCyc?.textContent).toContain("2s");
    expect(fireAllCyc?.disabled).toBe(true);

    // 3. Locked target wrecked while weapons are ready: Fire Main/Fire All show Wreck & disable, Volley & Intercept disable, status cue warns [Wreck]
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "BA",
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: true, ready_in_ms: 0, rounds: 10, rounds_max: 20 },
      ],
      contacts: contacts.map((c) => (c["designator"] === "BA" ? { ...c, reads_dead: true } : c)),
    });
    await tick();
    const slotsWreck = [...actionBar.querySelectorAll("button")] as HTMLButtonElement[];
    const fireMainWreck = slotsWreck.find((b) => b.textContent?.includes("Fire Main"));
    const fireAllWreck = slotsWreck.find((b) => b.textContent?.includes("Fire All"));
    expect(fireMainWreck?.disabled).toBe(true);
    expect(fireMainWreck?.textContent).toContain("Wreck");
    expect(fireAllWreck?.disabled).toBe(true);
    expect(actionBar.textContent).toContain("Lock: BA [Wreck]");
    expect((screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Intercept" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave HA: Weapons pane guards locked wreck & zero-round ready state and Combat Event pills click-to-lock live targets", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    // 1. Live hit notice on B2 renders as clickable Lock pill, while kill notice on BA stays non-clickable
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "BA",
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 20 },
        { ...weapons[1]!, id: "machine_gun", ready: true, ready_in_ms: 0, rounds: 200, rounds_max: 500 },
      ],
      contacts: [
        ...contacts,
        {
          ...contacts[0]!,
          designator: "B2",
          relation: "hostile",
          reads_dead: false,
          range_m: 310,
          bearing_deg: 90,
        },
      ],
      notices: [
        { kind: "hit", designator: "B2", section: "hull", spent: false },
        { kind: "kill", designator: "BA" },
      ],
    });
    await tick();

    // Zero-round weapon with stale ready:true must report data-ready="false" and disable
    const weaponsPane = screen.getByLabelText("weapons");
    const wpnBtns = [...weaponsPane.querySelectorAll("button.weapon-btn")] as HTMLButtonElement[];
    expect(wpnBtns[0]?.disabled).toBe(true);
    expect(wpnBtns[0]?.getAttribute("data-ready")).toBe("false");
    expect(wpnBtns[1]?.disabled).toBe(false);

    // Clickable Hit event pill locks B2; Kill event pill has no lock button
    const lockFromHit = screen.getByRole("button", { name: "Lock B2 from Hit event" });
    await fireEvent.click(lockFromHit);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK B2");
    expect(screen.queryByRole("button", { name: /Lock BA from Kill/i })).toBeNull();

    // 2. Locked target wrecked: even loaded ready weapon button disables with wreck tooltip
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "BA",
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: true, ready_in_ms: 0, rounds: 10, rounds_max: 20 },
      ],
      contacts: contacts.map((c) => (c["designator"] === "BA" ? { ...c, reads_dead: true } : c)),
      notices: [{ kind: "hit", designator: "BA", section: "hull", spent: false }],
    });
    await tick();
    const wreckedBtns = [...weaponsPane.querySelectorAll("button.weapon-btn")] as HTMLButtonElement[];
    expect(wreckedBtns[0]?.disabled).toBe(true);
    expect(wreckedBtns[0]?.title).toBe("Locked target is wrecked");
    expect(screen.queryByRole("button", { name: "Lock BA from Hit event" })).toBeNull();
  });

  it("Wave HC: critical alerts disable Vent when already holding & stopped and surface 1-click Next Hostile on locked wreck", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      weapons_free: false,
      speed_kph: 0,
      lock_designator: "BA",
      heat: { heat: 95, max: 100, overheated: true },
      contacts: [
        { ...contacts[0]!, designator: "BA", relation: "hostile", friendly: false, reads_dead: true },
        {
          ...contacts[0]!,
          designator: "B2",
          relation: "hostile",
          friendly: false,
          reads_dead: false,
          range_m: 310,
          bearing_deg: 90,
        },
      ],
    });
    await tick();

    const alertsBar = screen.getByLabelText("critical cockpit alerts");
    const alertBtns = [...alertsBar.querySelectorAll("button")] as HTMLButtonElement[];
    const ventBtn = alertBtns.find((b) => b.textContent?.trim() === "Vent (Hold + Stop)")!;
    expect(ventBtn.disabled).toBe(true);
    expect(ventBtn.title).toBe("Already holding fire and stopped");

    const nextFoeBtn = alertBtns.find((b) => b.textContent?.trim() === "Next Hostile (B2)")!;
    expect(nextFoeBtn.disabled).toBe(false);
    await fireEvent.click(nextFoeBtn);
    expect(app.helm).toHaveBeenLastCalledWith("LOCK B2");

    // Moving while overheated re-enables Vent
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      weapons_free: false,
      speed_kph: 22,
      heat: { heat: 95, max: 100, overheated: true },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Vent (Hold + Stop)" }) as HTMLButtonElement).disabled).toBe(false);
  });

  it("Wave HE: locked wreck enables single-hostile Cycle Lock, disables flank/evade maneuvers & friendly lock, and highlights stale contact scan button", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      immobile: false,
      lock_designator: "BA",
      lock_percent: 71,
      scan_tables: [["front", "left", "right", "engine"]],
      contacts: [
        {
          ...contacts[0]!,
          designator: "BA",
          relation: "hostile",
          friendly: false,
          reads_dead: true,
          age_s: 16,
          age_ms: 16_000,
          fatal: ["engine"],
          condition: { table: 0, bands: "gggd", age_ms: 1000 },
        },
        {
          ...contacts[0]!,
          designator: "B2",
          relation: "hostile",
          friendly: false,
          reads_dead: false,
          range_m: 310,
          bearing_deg: 90,
          age_s: 14,
          age_ms: 14_000,
        },
        {
          ...contacts[0]!,
          designator: "R2",
          relation: "friend",
          friendly: true,
          reads_dead: false,
          range_m: 150,
          bearing_deg: 180,
          age_s: 2,
          age_ms: 2000,
        },
      ],
    });
    await tick();

    // 1. Action bar Cycle Lock enables even with only 1 remaining live hostile (B2) and badges Next B2
    const actionBar = screen.getByLabelText("ground combat action bar");
    const cycleBtn = [...actionBar.querySelectorAll("button")].find((b) =>
      b.textContent?.includes("Cycle Lock"),
    ) as HTMLButtonElement;
    expect(cycleBtn).toBeDefined();
    expect(cycleBtn.textContent).toContain("Next B2");

    // 2. Target Dossier suppresses stale plot & Kill Shot on wreck, and disables Flank L/R, Break, Evade Break
    expect(screen.queryByLabelText("stale sensor plot warning")).toBeNull();
    expect(screen.queryByLabelText("critical fatal section")).toBeNull();
    expect((screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Flank R" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Break" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Evade Break" }) as HTMLButtonElement).disabled).toBe(true);

    // 3. Contacts table disables friendly lock button (R2)
    const rows = [...document.querySelectorAll(".contact")];
    const r2Row = rows.find((el) => el.querySelector(".desig")?.textContent === "R2")!;
    expect((r2Row.querySelector("button.desig") as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave HI: blocks friendly lock from arena map canvas & legend, hides compass lock pip on wreck, and badges map header [Wreck]", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    // 1. Friendly "+ RB" in legend renders as non-clickable text (never LOCK RB), while preserving legend text
    const legend = document.querySelector(".legendline")!;
    expect(legend.textContent).toContain("+ RB");
    const rbLegendBtn = [...legend.querySelectorAll("button")].find((b) =>
      b.textContent?.includes("RB"),
    );
    expect(rbLegendBtn).toBeUndefined();

    // Clicking friendly RB at (2, 9) -> canvas (12.5, 272.5) does not emit LOCK RB
    const canvas = document.querySelector("canvas")!;
    vi.mocked(app.helm).mockClear();
    await fireEvent.click(canvas, { clientX: 12, clientY: 272 });
    expect(app.helm).not.toHaveBeenCalled();

    // 2. Locked wreck hides compass locked target pip and tags map header with [Wreck]
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "BA",
      contacts: contacts.map((c) => (c["designator"] === "BA" ? { ...c, reads_dead: true } : c)),
    });
    await tick();

    expect(screen.queryByLabelText("compass locked target marker")).toBeNull();
    const mapLock = screen.getByLabelText("map locked target");
    expect(mapLock.textContent).toContain("Lock BA [Wreck]");
    expect(mapLock.classList.contains("wreck")).toBe(true);
  });

  it("Wave HK: disables active Hull Posture, blocks Arm on dry unarmed weapons (allows Disarm), and hides wreck odds/Face Target", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;

    // 1. Active Hull Posture disables its own button while non-active postures remain enabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      posture: "guard",
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: false, rounds: 0, rounds_max: 20, armed: null },
        { ...weapons[1]!, id: "machine_gun", ready: false, rounds: 0, rounds_max: 500, armed: { slot: 2, percent: 60 } },
      ],
    });
    await tick();
    expect((screen.getByRole("button", { name: "Guard" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Return" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Hold Position" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Dry unarmed weapon disables Arm button; dry armed weapon keeps Disarm enabled
    expect((screen.getByRole("button", { name: "Arm cannon" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Disarm machine_gun" }) as HTMLButtonElement).disabled).toBe(false);

    // 3. Locked wreck suppresses weapon odds chips & disables Face Target
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      heading_deg: (contacts[0]!["bearing_deg"] as number) ?? 0,
      lock_designator: "BA",
      lock_percent: 74,
      contacts: contacts.map((c) => (c["designator"] === "BA" ? { ...c, reads_dead: true } : c)),
    });
    await tick();
    expect(screen.queryByLabelText("locked target weapon odds")).toBeNull();
    const faceBtn = screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement;
    expect(faceBtn.disabled).toBe(true);
    expect(faceBtn.classList.contains("active")).toBe(false);
  });

  it("Wave HM: disables weapons-free auto-fire toggle when all weapons are dry (while keeping armed rule disarmable)", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      rules: [],
      weapons: weapons.map((w) => ({ ...w, ready: false, rounds: 0, rounds_max: 20, armed: null })),
    });
    await tick();
    const wfToggleDry = screen.getByRole("button", { name: "weapons free toggle" }) as HTMLButtonElement;
    expect(wfToggleDry.disabled).toBe(true);
    expect(wfToggleDry.title).toBe("All weapons out of ammo");

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      rules: raw["rules"],
      weapons: weapons.map((w) => ({ ...w, ready: false, rounds: 0, rounds_max: 20, armed: null })),
    });
    await tick();
    const wfToggleArmed = screen.getByRole("button", { name: "weapons free toggle" }) as HTMLButtonElement;
    expect(wfToggleArmed.disabled).toBe(false);
  });

  it("Wave HQ: action bar lock badge uses loaded weapon hit odds over dry primary and null-match wreck debrief dismiss persists", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;

    // 1. Mixed ammo: dry cannon (74%) + loaded coax (35%) -> action bar Lock slot reports 35%, not 74%
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "BA",
      lock_percent: 74,
      weapons: [
        { ...weapons[0]!, id: "cannon", ready: false, rounds: 0, rounds_max: 20, percent: 74 },
        { ...weapons[1]!, id: "coax", ready: true, rounds: 250, rounds_max: 500, percent: 35 },
      ],
    });
    await tick();
    const lockSlotBtn = screen.getByRole("button", { name: /Lock Nearest|Cycle Lock/i });
    expect(lockSlotBtn.textContent).toContain("35%");
    expect(lockSlotBtn.textContent).not.toContain("74%");

    // 2. Wreck debrief with match === 0 stays hidden after clicking Dismiss, and re-shows after returning alive
    cockpit.applyFrame({ ...raw, match: 0, wreck: true });
    await tick();
    expect(screen.getByLabelText("post-combat wreck debrief")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Dismiss" }));
    await tick();
    expect(screen.queryByLabelText("post-combat wreck debrief")).toBeNull();

    cockpit.applyFrame({ ...raw, match: 0, wreck: false });
    await tick();
    cockpit.applyFrame({ ...raw, match: 0, wreck: true });
    await tick();
    expect(screen.getByLabelText("post-combat wreck debrief")).toBeTruthy();
  });

  it("Wave HU: disables Fire Main, Fire All, Volley, Fire Locked, Squad Engage, and weapon buttons when locked onto a friendly contact", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;
    const weapons = raw["weapons"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      weapons_free: true,
      lock_designator: "R2",
      lock_percent: 82,
      weapons: weapons.map((w) => ({ ...w, ready: true, rounds: 10, rounds_max: 20, percent: 82 })),
      contacts: [
        {
          ...contacts[0]!,
          designator: "R2",
          friendly: false,
          relation: "own",
          party: "R",
          reads_dead: false,
        },
        {
          ...contacts[0]!,
          designator: "B1",
          friendly: false,
          relation: "hostile",
          party: "B",
          reads_dead: false,
        },
      ],
    });
    await tick();

    expect((screen.getByRole("button", { name: /Fire Main/i }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: /Fire All/i }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Squad Engage" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement).disabled).toBe(true);
    const wpnBtns = [...document.querySelectorAll("button.weapon-btn")] as HTMLButtonElement[];
    expect(wpnBtns.length).toBeGreaterThan(0);
    for (const btn of wpnBtns) {
      expect(btn.disabled).toBe(true);
    }
    expect(screen.queryByLabelText("locked target weapon odds")).toBeNull();
    expect(screen.getByRole("button", { name: /Cycle Lock/i }).textContent).toContain("Next B1");
  });

  it("Wave HW: CockpitScreen compass tape hides hostile locked-target pip when locked onto a friendly contact", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "R2",
      contacts: [
        { ...contacts[0]!, designator: "R2", friendly: false, relation: "own", party: "R", bearing_deg: 20, reads_dead: false },
        { ...contacts[0]!, designator: "B1", friendly: false, relation: "hostile", party: "B", bearing_deg: 45, reads_dead: false },
      ],
    });
    await tick();
    expect(document.querySelector(".compass-pip.locked")).toBeNull();

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: "B1",
      contacts: [
        { ...contacts[0]!, designator: "R2", friendly: false, relation: "own", party: "R", bearing_deg: 20, reads_dead: false },
        { ...contacts[0]!, designator: "B1", friendly: false, relation: "hostile", party: "B", bearing_deg: 45, reads_dead: false },
      ],
    });
    await tick();
    expect(document.querySelector(".compass-pip.locked")).not.toBeNull();
  });

  it("Wave HX: disables relation:'own' contact row lock, tags friendly target dossier, shows Startup on power:'offline', and skips friendly combat event lock pills", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "offline",
      lock_designator: "R2",
      contacts: [
        {
          ...contacts[0]!,
          designator: "R2",
          friendly: false,
          relation: "own",
          party: "R",
          reads_dead: false,
        },
        {
          ...contacts[0]!,
          designator: "B1",
          friendly: false,
          relation: "hostile",
          party: "B",
          reads_dead: false,
        },
      ],
      notices: [
        { kind: "hit", designator: "R2", weapon: "cannon", section: "hull" },
        { kind: "hit", designator: "B1", weapon: "cannon", section: "hull" },
      ],
    });
    await tick();

    // relation:"own" contact row lock button is disabled as friendly
    const r2LockBtn = screen.getByRole("button", { name: "R2" }) as HTMLButtonElement;
    expect(r2LockBtn.disabled).toBe(true);
    expect(r2LockBtn.title).toBe("Friendly unit");

    // Target dossier tags locked friendly relation & Friendly badge
    const dossier = screen.getByLabelText("locked target dossier");
    expect(dossier.getAttribute("data-relation")).toBe("friendly");
    expect(dossier.textContent).toContain("Friendly");

    // Status pane shows Startup button when power is "offline"
    expect(screen.getByRole("button", { name: "Startup" })).toBeTruthy();

    // Combat event pills skip friendly R2 from clickable LOCK pills while keeping hostile B1 clickable
    expect(screen.queryByRole("button", { name: /Lock R2 from/i })).toBeNull();
    expect(screen.getByRole("button", { name: /Lock B1 from/i })).toBeTruthy();
  });

  it("Wave IB: enforces Compact odds floor, guards power-offline/immobile motion & weapons, blocks friendly-target offensive maneuvers, and disables mind ROM profiles", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    // 1. Compact odds floor 555 permille (56%): disables 40% preset, sets slider min=56, lifts Arm label >=60%, and disables ROM mind profile
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: false,
      odds_floor_permille: 555,
      rules: [],
      mind: {
        name: "Standard Doctrine",
        profiles: ["Line", "Flank"],
        active: 0,
        class: "0",
        core: "I",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: null,
        off: false,
      },
    });
    await tick();

    const preset40 = screen.getByRole("button", { name: "40%" }) as HTMLButtonElement;
    const preset60 = screen.getByRole("button", { name: "60%" }) as HTMLButtonElement;
    expect(preset40.disabled).toBe(true);
    expect(preset60.disabled).toBe(false);
    const oddsSlider = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    expect(Number(oddsSlider.min)).toBe(56);

    const flankProfile = screen.getByRole("button", { name: "Flank" }) as HTMLButtonElement;
    expect(flankProfile.disabled).toBe(true);

    // Higher floor (700 -> 70%) disables both 40% and 60% presets and clamps Fire Rule emission to >= 70
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: false,
      odds_floor_permille: 700,
      rules: [],
    });
    await tick();
    expect((screen.getByRole("button", { name: "60%" }) as HTMLButtonElement).disabled).toBe(true);
    await fireEvent.click(screen.getByLabelText("weapons free toggle"));
    expect(app.helm).toHaveBeenLastCalledWith("FIRE ALL WHEN odds >= 70 AND target = best_hostile");

    // 2. Power offline disables weapons, Volley, Fire Locked, Heading North, and shows Reactor Cold in action bar
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "off",
      immobile: false,
      lock_designator: "B1",
      contacts: [
        {
          ...contacts[0]!,
          designator: "B1",
          friendly: false,
          relation: "hostile",
          party: "B",
          reads_dead: false,
          bearing_deg: 90,
        },
      ],
    });
    await tick();
    expect((screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Heading North" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByLabelText("ground combat action bar").textContent).toContain("Reactor Cold");

    // 3. Immobile online hull disables Intercept & Drive Hold while keeping Volley & Heading pivot enabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: true,
      lock_designator: "B1",
      contacts: [
        {
          ...contacts[0]!,
          designator: "B1",
          friendly: false,
          relation: "hostile",
          party: "B",
          reads_dead: false,
          bearing_deg: 90,
          cell: [30, 22],
        },
      ],
    });
    await tick();
    expect((screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Heading North" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Intercept" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Drive Hold" }) as HTMLButtonElement).disabled).toBe(true);

    // 4. Locked friendly (relation:"own") disables Flank L, Flank R, Break, Evade Break while keeping Face Target enabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: false,
      heading_deg: 45,
      lock_designator: "R2",
      contacts: [
        {
          ...contacts[0]!,
          designator: "R2",
          friendly: false,
          relation: "own",
          party: "R",
          reads_dead: false,
          bearing_deg: 90,
        },
      ],
    });
    await tick();
    expect((screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Flank R" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Break" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Evade Break" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement).disabled).toBe(false);
  });

  it("Wave IK: Squad Support targets own callsign by default or locked live ally matching server ORDER SUPPORT contract", async () => {
    const { cockpit, app } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    const contacts = raw["contacts"] as Array<Record<string, unknown>>;

    // Default (no friendly lock) -> ORDER ALL SUPPORT <own callsign>
    const supportBtn = screen.getByRole("button", { name: "Squad Support" }) as HTMLButtonElement;
    await fireEvent.click(supportBtn);
    expect(app.helm).toHaveBeenLastCalledWith(`ORDER ALL SUPPORT ${cockpit.frame!.callsign}`);

    // Locked onto live ally R2 -> ORDER ALL SUPPORT R2
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      lock_designator: "R2",
      contacts: [
        {
          ...contacts[0]!,
          designator: "R2",
          friendly: false,
          relation: "own",
          party: "R",
          reads_dead: false,
        },
      ],
    });
    await tick();
    await fireEvent.click(supportBtn);
    expect(app.helm).toHaveBeenLastCalledWith("ORDER ALL SUPPORT R2");
  });

  it("Wave IL: Squad Advance targets active objective or first map spot, highlights active advance order, and disables when wrecked or spotless", async () => {
    const { cockpit, app } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    const baseMap = json("arena_map.json");

    // Map with spots A and B, active objective letter B -> prefers B over A
    cockpit.applyMap({
      ...baseMap,
      spots: [
        { letter: "A", name: "North Ridge", cell: [4, 4] },
        { letter: "B", name: "Central Crossroads", cell: [10, 10] },
      ],
    });
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      objective: { cell: [10, 10], letter: "B", radius_cells: 4 },
      detachment: detachmentWithOrder("ADVANCE 10,10"),
    });
    await tick();

    const advObjBtn = screen.getByRole("button", { name: "Squad Advance (B)" }) as HTMLButtonElement;
    expect(advObjBtn.disabled).toBe(false);
    expect(advObjBtn.getAttribute("aria-pressed")).toBe("true");
    await fireEvent.click(advObjBtn);
    expect(app.helm).toHaveBeenLastCalledWith("ORDER DT:7:8:9 ALL ADVANCE B");

    // Without active objective, falls back to first map spot A
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      objective: null,
      order: null,
    });
    await tick();

    const advFallbackBtn = screen.getByRole("button", { name: "Squad Advance (A)" }) as HTMLButtonElement;
    expect(advFallbackBtn.disabled).toBe(false);
    expect(advFallbackBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(advFallbackBtn);
    expect(app.helm).toHaveBeenLastCalledWith("ORDER ALL ADVANCE A");

    // Wrecked hull disables Squad Advance
    cockpit.applyFrame({
      ...raw,
      wreck: true,
      power: "online",
      objective: null,
      order: null,
    });
    await tick();
    expect((screen.getByRole("button", { name: "Squad Advance (A)" }) as HTMLButtonElement).disabled).toBe(true);

    // Map with zero spots and no objective disables Squad Advance
    cockpit.applyMap({
      ...baseMap,
      spots: [],
    });
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      objective: null,
      order: null,
    });
    await tick();
    expect((screen.getByRole("button", { name: "Squad Advance" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave IP: Ambush/Assault omit EMCON without ECM pod and Ambush/Vent omit SPEED 0 when immobile or power cold", async () => {
    const { cockpit, app } = await seated();
    const helmMock = vi.mocked(app.helm);
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;

    // Non-ECM hull online & mobile -> Ambush omits EMCON off, Assault omits EMCON on
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: false,
      ecm: null,
      weapons_free: true,
    });
    await tick();
    helmMock.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Ambush" }));
    expect(helmMock.mock.calls.map((c) => c[0])).toEqual(["FIRE HOLD", "SPEED 0 QUIET"]);

    helmMock.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Assault" }));
    expect(helmMock.mock.calls.map((c) => c[0])).toEqual(["FIRE FREE"]);

    // Immobile + overheated non-ECM hull -> Ambush and Vent omit SPEED 0 QUIET
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: true,
      ecm: null,
      weapons_free: true,
      heat: { heat: 96, max: 100, overheated: true },
    });
    await tick();
    helmMock.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Ambush" }));
    expect(helmMock.mock.calls.map((c) => c[0])).toEqual(["FIRE HOLD"]);

    helmMock.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Vent (Hold + Stop)" }));
    expect(helmMock.mock.calls.map((c) => c[0])).toEqual(["FIRE HOLD"]);
  });

  it("Wave IQ: Ground target dossier weapon odds, Fire Best, Volley, and closest-threat Face disable when reactor power is offline or starting", async () => {
    const { cockpit } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;

    const baseContacts = [
      {
        designator: "B1",
        class: "line_tank",
        relation: "hostile",
        friendly: false,
        reads_dead: false,
        moving: false,
        cell: [20, 20],
        range_m: 150,
        band: "close",
        bearing_deg: 180,
        relative_deg: 180,
        aspect: "front",
        age_ms: 100,
        health: "intact",
        odds: [
          { weapon: "cannon", p_permille: 820, percent: 82 },
          { weapon: "coax", p_permille: 740, percent: 74 },
        ],
      },
    ];
    const baseWeapons = [
      { id: "cannon", ready: true, ready_in_ms: 0, rounds: 10, rounds_max: 12, heat: 12, range_m: 400, armed: null },
      { id: "coax", ready: true, ready_in_ms: 0, rounds: 20, rounds_max: 24, heat: 5, range_m: 300, armed: null },
    ];

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "off",
      immobile: false,
      heading_deg: 0,
      lock_designator: "B1",
      lock_percent: 82,
      lock_range_m: 150,
      contacts: baseContacts,
      weapons: baseWeapons,
    });
    await tick();

    const oddsWrap = screen.getByLabelText("locked target weapon odds");
    const oddsBtns = Array.from(oddsWrap.querySelectorAll("button")) as HTMLButtonElement[];
    expect(oddsBtns.length).toBeGreaterThan(0);
    expect(oddsBtns.every((b) => b.disabled)).toBe(true);
    expect((screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: /^Volley \(2\)/ }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "turn front armor toward closest threat" }) as HTMLButtonElement).disabled).toBe(true);

    // Reactor starting keeps dossier fire & Face threat disabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "starting",
      immobile: false,
      heading_deg: 0,
      lock_designator: "B1",
      lock_percent: 82,
      lock_range_m: 150,
      contacts: baseContacts,
      weapons: baseWeapons,
    });
    await tick();
    expect((screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: /^Volley \(2\)/ }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "turn front armor toward closest threat" }) as HTMLButtonElement).disabled).toBe(true);

    // Reactor online re-enables all of them cleanly
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      immobile: false,
      heading_deg: 0,
      lock_designator: "B1",
      lock_percent: 82,
      lock_range_m: 150,
      contacts: baseContacts,
      weapons: baseWeapons,
    });
    await tick();
    const onlineOddsBtns = Array.from(
      screen.getByLabelText("locked target weapon odds").querySelectorAll("button"),
    ) as HTMLButtonElement[];
    expect(onlineOddsBtns.every((b) => !b.disabled)).toBe(true);
    expect((screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: /^Volley \(2\)/ }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "turn front armor toward closest threat" }) as HTMLButtonElement).disabled).toBe(false);
  });

  it("Wave IS: Ground Cockpit disables auto-fire weapon select, odds slider, and odds presets when unarmed with all weapons dry", async () => {
    const { cockpit, app } = await seated();
    const helmMock = vi.mocked(app.helm);
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;

    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      rules: [],
      weapons: [
        { id: "cannon", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 12, heat: 12, range_m: 400, armed: null },
      ],
    });
    await tick();

    const sel = screen.getByLabelText("weapons free weapon") as HTMLSelectElement;
    const slider = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    const presetsWrap = screen.getByRole("group", { name: "weapons free odds presets" });
    const presetBtns = Array.from(presetsWrap.querySelectorAll("button")) as HTMLButtonElement[];
    expect(sel.disabled).toBe(true);
    expect(slider.disabled).toBe(true);
    expect(presetBtns.length).toBe(3);
    expect(presetBtns.every((b) => b.disabled)).toBe(true);

    helmMock.mockClear();
    await fireEvent.click(presetBtns[1]!);
    expect(helmMock).not.toHaveBeenCalled();

    // Reloaded weapon re-enables auto-fire controls cleanly
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      rules: [],
      weapons: [
        { id: "cannon", ready: true, ready_in_ms: 0, rounds: 6, rounds_max: 12, heat: 12, range_m: 400, armed: null },
      ],
    });
    await tick();
    expect((screen.getByLabelText("weapons free weapon") as HTMLSelectElement).disabled).toBe(false);
    expect((screen.getByLabelText("weapons free odds") as HTMLInputElement).disabled).toBe(false);
  });

  it("Wave IT: Ground Combat Action Bar disables ECM / EMCON when chassis has no ECM pod and reflects Active/Standby when mounted", async () => {
    const { cockpit, app } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;

    // Chassis with no ECM pod (ecm: null): ECM / EMCON slot must disable with "No ECM" badge
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      ecm: null,
    });
    await tick();
    const bar = screen.getByLabelText("ground combat action bar");
    const noEcmBtn = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("ECM / EMCON"),
    ) as HTMLButtonElement | undefined;
    expect(noEcmBtn).toBeDefined();
    expect(noEcmBtn!.disabled).toBe(true);
    expect(noEcmBtn!.textContent).toContain("No ECM");

    // Mounted ECM pod off: enabled with Standby badge, prefills "emcon on"
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      ecm: "off",
    });
    await tick();
    const offBtn = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("ECM / EMCON"),
    ) as HTMLButtonElement;
    expect(offBtn.disabled).toBe(false);
    expect(offBtn.textContent).toContain("Standby");
    vi.mocked(app.focusComposer).mockClear();
    await fireEvent.click(offBtn);
    expect(app.focusComposer).toHaveBeenCalledWith("emcon on");

    // Mounted ECM pod on: enabled with Active badge, prefills "emcon off"
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      ecm: "on",
    });
    await tick();
    const onBtn = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("ECM / EMCON"),
    ) as HTMLButtonElement;
    expect(onBtn.disabled).toBe(false);
    expect(onBtn.textContent).toContain("Active");
    vi.mocked(app.focusComposer).mockClear();
    await fireEvent.click(onBtn);
    expect(app.focusComposer).toHaveBeenCalledWith("emcon off");
  });

  it("Wave IZ + B-115: a neutral lock is asked about once and then fired on, while maneuvers and Squad Engage stay blocked", async () => {
    const { cockpit, app } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      lock_designator: "N1",
      lock_range_m: 120,
      lock_percent: 92,
      weapons: [
        { id: "cannon", ready: true, ready_in_ms: 0, rounds: 6, rounds_max: 12, heat: 12, range_m: 400, armed: null },
      ],
      contacts: [
        {
          designator: "N1",
          party: "N",
          class: "truck",
          friendly: false,
          relation: "neutral",
          reads_dead: false,
          range_m: 120,
          band: "close",
          bearing_deg: 90,
          relative_deg: 0,
          aspect: "rear",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 92, p_permille: 920 }],
          cell: [12, 10],
        },
      ],
    });
    await tick();

    const dossier = screen.getByLabelText("locked target dossier");
    expect(dossier.getAttribute("data-relation")).toBe("neutral");
    expect(dossier.textContent).toContain("Neutral");

    // The row's lock button works; Flank L and Squad Engage stay a hostile's alone
    expect((screen.getByRole("button", { name: "N1" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Squad Engage" }) as HTMLButtonElement).disabled).toBe(true);

    // The first press names the relation and sends nothing; the second fires, from any control
    const volley = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    const fireLocked = screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement;
    expect(volley.title).toBe("Neutral target locked: press twice to fire");
    vi.mocked(app.helm).mockClear();
    await fireEvent.click(volley);
    expect(app.helm).not.toHaveBeenCalled();
    expect(cockpit.notices.at(-1)).toBe(
      "N1 is neutral. Nothing was fired: press again to fire on them.",
    );
    await fireEvent.click(volley);
    await fireEvent.click(fireLocked);
    await fireEvent.click(document.querySelector("button.weapon-btn")!);
    expect(vi.mocked(app.helm).mock.calls).toEqual([["FIRE ALL"], ["FIRE"], ["FIRE cannon"]]);

    // A lock dropped and taken again is asked about again, here by the picture's own key
    const held = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    cockpit.applyFrame({ ...held, lock_designator: null });
    await tick();
    cockpit.applyFrame(held);
    await tick();
    vi.mocked(app.helm).mockClear();
    app.picture.on = true;
    await tick();
    const picture = screen.getByRole("application");
    await fireEvent.keyDown(picture, { key: "g" });
    expect(app.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(picture, { key: "g" });
    expect(vi.mocked(app.helm).mock.calls).toEqual([["FIRE ALL"]]);

    // A friendly is still refused, and the key says why
    cockpit.applyFrame({
      ...held,
      contacts: (held["contacts"] as Record<string, unknown>[]).map((c) => ({
        ...c,
        friendly: true,
        relation: "friend",
      })),
    });
    await tick();
    vi.mocked(app.helm).mockClear();
    await fireEvent.keyDown(picture, { key: "g" });
    await fireEvent.keyDown(picture, { key: "!", shiftKey: true });
    expect(app.helm).not.toHaveBeenCalled();
    expect(cockpit.notices.slice(-2)).toEqual([
      "N1 is friendly. Nothing was fired.",
      "N1 is friendly. Nothing was fired.",
    ]);
    cockpit.applyFrame(held);
    await tick();

    // Ground combat action bar Fire Main fills the line, with the "Neutral" badge
    const bar = screen.getByLabelText("ground combat action bar");
    const fireMainBtn = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("Fire Main"),
    ) as HTMLButtonElement;
    expect(fireMainBtn.disabled).toBe(false);
    expect(fireMainBtn.textContent).toContain("Neutral");
  });

  it("B-451: the action bar's lock slot names the nearest hostile, and is off with none to lock", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const base = (raw["contacts"] as Record<string, unknown>[])[0]!;
    const contact = (designator: string, relation: string, range_m: number): Record<string, unknown> => ({
      ...base,
      designator,
      relation,
      friendly: relation === "friend",
      reads_dead: false,
      range_m,
    });
    const slot = (): HTMLButtonElement =>
      [...screen.getByLabelText("ground combat action bar").querySelectorAll("button")].find((b) =>
        b.textContent?.includes("Lock Nearest"),
      ) as HTMLButtonElement;
    const fill = vi.spyOn(app, "focusComposer").mockImplementation(() => {});
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: null,
      contacts: [contact("RA", "friend", 50), contact("BA", "hostile", 400), contact("BC", "hostile", 150)],
    });
    await tick();
    await fireEvent.click(slot());
    expect(fill).toHaveBeenLastCalledWith("lock BC");

    cockpit.applyFrame({ ...raw, wreck: false, lock_designator: null, contacts: [contact("RA", "friend", 50)] });
    await tick();
    expect(slot().disabled).toBe(true);
    expect(slot().title).toContain("No hostile contact to lock");
    expect(document.body.textContent).not.toContain("Press [3] Lock");
  });

  it("Wave JD: CockpitScreen disables empty contact/event filter tabs, disables already-locked event lock pills, and clears Stop active highlight when cold", async () => {
    const { cockpit } = await seated();
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "off",
      speed_kph: 0,
      lock_designator: "B1",
      contacts: [
        {
          designator: "B1",
          party: "B",
          class: "line_tank",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          range_m: 180,
          band: "close",
          bearing_deg: 90,
          relative_deg: 0,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 75, p_permille: 750 }],
          cell: [14, 10],
        },
      ],
      notices: [{ kind: "hit", designator: "B1", section: "hull", spent: false }],
    });
    await tick();

    // 1. Empty Allies (0) contact filter tab disables while populated Hostiles (1) stays enabled
    expect((screen.getByRole("button", { name: "Allies" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Hostiles" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Cold reactor clears Stop active highlight and aria-pressed while disabled
    const stopBtn = screen.getByRole("button", { name: "Stop" }) as HTMLButtonElement;
    expect(stopBtn.disabled).toBe(true);
    expect(stopBtn.classList.contains("active")).toBe(false);
    expect(stopBtn.getAttribute("aria-pressed")).toBe("false");

    // 3. Empty Incoming/Alerts combat event filter tabs disable while populated Hits stays enabled
    const evFilterGroup = screen.getByRole("group", { name: "filter combat events" });
    const evBtns = Array.from(evFilterGroup.querySelectorAll("button")) as HTMLButtonElement[];
    const hitsBtn = evBtns.find((b) => b.textContent?.startsWith("Hits"))!;
    const incomingBtn = evBtns.find((b) => b.textContent?.startsWith("Incoming"))!;
    const alertsBtn = evBtns.find((b) => b.textContent?.startsWith("Alerts"))!;
    expect(hitsBtn.disabled).toBe(false);
    expect(incomingBtn.disabled).toBe(true);
    expect(alertsBtn.disabled).toBe(true);

    // 4. Combat event lock pill for already-locked B1 disables with descriptive tooltip
    const lockedEvPill = screen.getByRole("button", { name: "Lock B1 from Hit event" }) as HTMLButtonElement;
    expect(lockedEvPill.disabled).toBe(true);
    expect(lockedEvPill.getAttribute("aria-pressed")).toBe("true");
    expect(lockedEvPill.title).toBe("B1 already locked");
  });

  it("Wave JH + B-115: Cockpit map click, legend & event pills lock a neutral and guard friendly/wreck contacts, header tags [Neutral]/[Ally], and cold reactor clears heading active state", async () => {
    const { cockpit, app } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "off",
      heading_deg: 0,
      lock_designator: "N1",
      contacts: [
        {
          designator: "N1",
          party: "N",
          class: "truck",
          friendly: false,
          relation: "neutral",
          reads_dead: false,
          range_m: 120,
          band: "close",
          bearing_deg: 90,
          relative_deg: 90,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 80, p_permille: 800 }],
          cell: [36, 14],
        },
        {
          designator: "R2",
          party: "R",
          class: "line_tank",
          friendly: true,
          relation: "friend",
          reads_dead: false,
          range_m: 90,
          band: "close",
          bearing_deg: 45,
          relative_deg: 45,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [],
          cell: [34, 14],
        },
        {
          designator: "B1",
          party: "B",
          class: "line_tank",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          range_m: 200,
          band: "medium",
          bearing_deg: 180,
          relative_deg: 180,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 65, p_permille: 650 }],
          cell: [40, 14],
        },
      ],
    });
    await tick();

    // 1. Map header lock pill tags [Neutral] and suppresses target terrain cover pill
    const mapLock = screen.getByLabelText("map locked target");
    expect(mapLock.textContent).toBe("Lock N1 [Neutral]");
    expect(mapLock.getAttribute("data-relation")).toBe("neutral");
    const terrainBar = document.querySelector(".terrain-intel");
    expect(terrainBar?.textContent ?? "").not.toContain("N1:");

    // 2. Cold reactor clears Heading North active highlight and aria-pressed while disabled
    const northBtn = screen.getByRole("button", { name: "Heading North" }) as HTMLButtonElement;
    expect(northBtn.disabled).toBe(true);
    expect(northBtn.classList.contains("active")).toBe(false);
    expect(northBtn.getAttribute("aria-pressed")).toBe("false");

    // 3. Map legend offers the neutral (N1) and the hostile (B1), and keeps friendly (R2) non-clickable
    const legendBtns = [...document.querySelectorAll("button.legend-btn")] as HTMLButtonElement[];
    const neutLegend = legendBtns.find((b) => b.textContent?.includes("N1"));
    const allyLegend = legendBtns.find((b) => b.textContent?.includes("R2"));
    const foeLegend = legendBtns.find((b) => b.textContent?.includes("B1"));
    expect(neutLegend?.disabled).toBe(false);
    expect(allyLegend).toBeUndefined();
    expect(foeLegend?.disabled).toBe(false);

    // 4. The legend button, the event pill and a click on the arena map each lock neutral N1
    const canvas = screen.getByLabelText("arena window") as HTMLCanvasElement;
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      lock_designator: null,
      contacts: cockpit.frame!.contacts,
      notices: [{ kind: "hit", designator: "N1", weapon: "cannon", section: "hull" }],
    });
    await tick();
    vi.mocked(app.helm).mockClear();
    await fireEvent.click(neutLegend!);
    await fireEvent.click(screen.getByRole("button", { name: /Lock N1 from/i }));
    await fireEvent.click(canvas, { clientX: 182, clientY: 247 });
    expect(vi.mocked(app.helm).mock.calls).toEqual([["LOCK N1"], ["LOCK N1"], ["LOCK N1"]]);

    // 5. Switching lock to friendly R2 tags map header [Ally]
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      heading_deg: 0,
      lock_designator: "R2",
      contacts: [
        {
          designator: "R2",
          party: "R",
          class: "line_tank",
          friendly: true,
          relation: "friend",
          reads_dead: false,
          range_m: 90,
          band: "close",
          bearing_deg: 45,
          relative_deg: 45,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [],
          cell: [34, 14],
        },
      ],
    });
    await tick();
    expect(screen.getByLabelText("map locked target").textContent).toBe("Lock R2 [Ally]");
    expect(screen.getByLabelText("map locked target").getAttribute("data-relation")).toBe("friendly");
  });

  it("Wave JI: clears active/ready highlights on disabled Volley, Face Target, Flank, Intercept, Drive Obj, and Drive Hold buttons", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;

    // 1. Neutral lock clears Volley .ready-volley, and Flank/Break active state while disabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "online",
      heading_deg: 45,
      lock_designator: "N1",
      contacts: [
        {
          designator: "N1",
          party: "N",
          class: "truck",
          friendly: false,
          relation: "neutral",
          reads_dead: false,
          range_m: 120,
          band: "close",
          bearing_deg: 90,
          relative_deg: 45,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 80, p_permille: 800 }],
          cell: [18, 10],
        },
      ],
    });
    await tick();
    const volleyBtn = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyBtn.classList.contains("ready-volley")).toBe(false);
    const flankL = screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement;
    expect(flankL.disabled).toBe(true);
    expect(flankL.classList.contains("active")).toBe(false);
    expect(flankL.getAttribute("aria-pressed")).toBe("false");

    // 2. Cold reactor + active HOLD motor clears Face Target, Drive Hold, and Intercept active/pressed state while disabled
    cockpit.applyFrame({
      ...raw,
      wreck: false,
      power: "off",
      immobile: false,
      heading_deg: 90,
      lock_designator: "B1",
      contacts: [
        {
          designator: "B1",
          party: "B",
          class: "line_tank",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          range_m: 140,
          band: "close",
          bearing_deg: 90,
          relative_deg: 0,
          aspect: "front",
          moving: false,
          age_s: 0,
          age_ms: 0,
          condition: null,
          fatal: [],
          odds: [{ weapon: "cannon", percent: 75, p_permille: 750 }],
          cell: [18, 10],
        },
      ],
    });
    await tick();
    const faceBtn = screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement;
    expect(faceBtn.disabled).toBe(true);
    expect(faceBtn.classList.contains("active")).toBe(false);
    expect(faceBtn.getAttribute("aria-pressed")).toBe("false");
    const holdBtn = screen.getByRole("button", { name: "Drive Hold" }) as HTMLButtonElement;
    expect(holdBtn.disabled).toBe(true);
    const interceptBtn = screen.getByRole("button", { name: "Intercept" }) as HTMLButtonElement;
    expect(interceptBtn.disabled).toBe(true);
    expect(interceptBtn.title).toContain("Reactor offline");
  });

  it("Wave JN: wrecked ground hull zeroes Hull Integrity, grays DollView cells, and suppresses own-armor advisory", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    raw["wreck"] = true;
    raw["sections"] = [
      {
        id: "hull",
        condition: "scarred",
        internals: 65,
        internals_max: 100,
        facets: [
          { id: "front", armor: 20, armor_max: 100 },
          { id: "left", armor: 90, armor_max: 100 },
          { id: "right", armor: 90, armor_max: 100 },
          { id: "rear", armor: 90, armor_max: 100 },
        ],
      },
    ];
    cockpit.applyFrame(raw);
    await tick();

    const hullBar = screen.getByLabelText("own hull integrity");
    expect(hullBar.textContent).toContain("Hull Integrity 0%");
    expect(hullBar.getAttribute("data-tone")).toBe("critical");
    expect(screen.queryByLabelText("own hull armor advisory")).toBeNull();

    const doll = screen.getByRole("img", { name: "Tracked tank armor" });
    const rects = [...doll.querySelectorAll("rect")];
    expect(rects.length).toBeGreaterThan(0);
    for (const r of rects) {
      expect(["#4a4a52", "#6a6a72"]).toContain(r.getAttribute("fill"));
    }
    expect(rects[0]?.querySelector("title")?.textContent).toContain("wrecked");
  });

  it("Wave JS: wrecked own hull updates action bar badges/active states and mind switch cooldown disables profile switch", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");

    // 1. Review B-10: Mind profile switch cooldown compares absolute `next_switch_ms` against arena clock `t_ms`
    cockpit.applyFrame({
      ...raw,
      t_ms: 10000,
      wreck: false,
      mind: {
        name: "Standard Doctrine",
        profiles: ["Line", "Hunter"],
        active: 0,
        class: "II",
        core: "II",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: 35000,
        off: false,
      },
    });
    await tick();
    const hunterBtn = screen.getByRole("button", { name: "Hunter" }) as HTMLButtonElement;
    expect(hunterBtn.disabled).toBe(true);
    expect(hunterBtn.title).toContain("cooling down");
    expect(document.body.textContent).not.toContain("35000");

    // Once arena clock reaches `next_switch_ms` (35000), switching unlocks even while `next_switch_ms` remains non-zero
    cockpit.applyFrame({
      ...raw,
      t_ms: 35000,
      wreck: false,
      mind: {
        name: "Standard Doctrine",
        profiles: ["Line", "Hunter"],
        active: 0,
        class: "II",
        core: "II",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: 35000,
        off: false,
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Hunter" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Wrecked own hull badges action bar slots Wreck/Offline and clears active/pressed state on posture, EMCON, rules, and Best weapon badge
    cockpit.applyFrame({
      ...raw,
      wreck: true,
      power: "on",
      ecm: "on",
      weapons_free: true,
      posture: "guard",
      motor: { goal: "B", outcome: null },
      mind: {
        name: "Standard Doctrine",
        profiles: ["Line", "Hunter"],
        active: 0,
        class: "II",
        core: "II",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: null,
        off: false,
      },
    });
    await tick();

    const bar = screen.getByLabelText("ground combat action bar");
    const slots = [...bar.querySelectorAll("button")] as HTMLButtonElement[];
    const fireMain = slots.find((b) => b.textContent?.includes("Fire Main"))!;
    const fireAll = slots.find((b) => b.textContent?.includes("Fire All"))!;
    const emconSlot = slots.find((b) => b.textContent?.includes("ECM / EMCON"))!;
    const gateSlot = slots.find((b) => b.textContent?.includes("Weapons Hold"))!;
    expect(fireMain.disabled).toBe(true);
    expect(fireMain.textContent).toContain("Wreck");
    expect(fireAll.disabled).toBe(true);
    expect(fireAll.textContent).toContain("Wreck");
    expect(emconSlot.textContent).toContain("Offline");
    expect(gateSlot.textContent).toContain("Offline");

    const guardBtn = screen.getByRole("button", { name: "Guard" }) as HTMLButtonElement;
    expect(guardBtn.disabled).toBe(true);
    expect(guardBtn.getAttribute("aria-pressed")).toBe("false");
    const emconBtn = screen.getByRole("button", { name: "EMCON" }) as HTMLButtonElement;
    expect(emconBtn.disabled).toBe(true);
    expect(emconBtn.getAttribute("aria-pressed")).toBe("false");
    const driveOffBtn = screen.getByRole("button", { name: "Drive Off" }) as HTMLButtonElement;
    expect(driveOffBtn.disabled).toBe(true);
    expect(driveOffBtn.getAttribute("aria-pressed")).toBe("false");
    const wfToggle = screen.getByLabelText("weapons free toggle") as HTMLButtonElement;
    expect(wfToggle.disabled).toBe(true);
    expect(wfToggle.getAttribute("aria-pressed")).toBe("false");
    expect(document.querySelector(".best-wpn-pill")).toBeNull();
  });

  it("Wave JT: wrecked own hull hides target dossier fire/stale recommendations, clears ready/danger highlights, and adds destroyed tooltips", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    cockpit.applyFrame({
      ...raw,
      wreck: true,
      power: "on",
      lock_designator: "B1",
      lock_range_m: 160,
      lock_percent: 82,
      contacts: [
        {
          designator: "B1",
          party: "B",
          class: "line_tank",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          range_m: 160,
          band: "close",
          bearing_deg: 180,
          relative_deg: 180,
          aspect: "rear",
          moving: false,
          age_s: 14,
          age_ms: 14000,
          condition: { table: 0, bands: "grrr", age_ms: 20000 },
          fatal: ["reactor"],
          odds: [{ weapon: "cannon", percent: 82, p_permille: 820 }],
          cell: [18, 10],
        },
      ],
      scan_tables: [["hull", "reactor", "turret", "drive"]],
    });
    await tick();

    expect(document.querySelector(".dossier-best")).toBeNull();
    expect(document.querySelector(".dossier-range-advice")).toBeNull();
    expect(document.querySelector(".dossier-stale")).toBeNull();
    expect(document.querySelector(".dossier-vital-crit")).toBeNull();
    expect(document.querySelector(".dossier-scan-age")?.getAttribute("data-stale")).toBe("false");

    const oddsChip = document.querySelector(".wpn-odds-chip") as HTMLButtonElement | null;
    expect(oddsChip).not.toBeNull();
    expect(oddsChip?.disabled).toBe(true);
    expect(oddsChip?.classList.contains("ready")).toBe(false);
    expect(oddsChip?.title).toBe("Vehicle destroyed");

    const scanLockBtn = screen.getByRole("button", { name: "Scan Lock" }) as HTMLButtonElement;
    expect(scanLockBtn.disabled).toBe(true);
    expect(scanLockBtn.title).toBe("Vehicle destroyed");

    const threatBtn = screen.getByLabelText("closest hostile threat advisory") as HTMLButtonElement;
    expect(threatBtn.disabled).toBe(true);
    expect(threatBtn.classList.contains("danger")).toBe(false);
    expect(threatBtn.title).toBe("Vehicle destroyed");
  });

  it("Wave KB: wrecked ground cockpit surfaces Vehicle destroyed tooltips, clears pressed/overheat states, and blocks speed slider/preset motion", async () => {
    const { app, cockpit } = await seated();
    const raw = json("cockpit_frame.json");
    cockpit.applyFrame({
      ...raw,
      wreck: true,
      power: "on",
      heat: { heat: 90, max: 100, overheated: false },
      lock_designator: "B1",
      detachment: {
        id: "7",
        revision: "1",
        term: "2",
        leader_slot: 1,
        slots: [
          {
            slot: 1,
            callsign: "R1",
            pilot: "Lead",
            controller: "player",
            order_prefill: "ORDER DT:7:1:2 1 ",
          },
        ],
        all_order_prefill: "ORDER DT:7:1:2 ALL ",
        my_order: {
          sequence: "4",
          from: "R1",
          objective: "HOLD RIDGE B",
          response: "wilco",
        },
        wilco_command: "WILCO DT:7:1 4",
        negative_command: "NEGATIVE DT:7:1 4",
      },
      weapons: [
        {
          id: "cannon",
          ready: true,
          ready_in_ms: 0,
          rounds: 12,
          rounds_max: 24,
          heat: 25,
          armed: null,
        },
      ],
      notices: [{ kind: "hit", designator: "B1", section: "hull", spent: false }],
      contacts: [
        {
          designator: "B1",
          party: "B",
          class: "line_tank",
          friendly: false,
          relation: "hostile",
          reads_dead: false,
          range_m: 160,
          band: "close",
          bearing_deg: 180,
          relative_deg: 180,
          aspect: "rear",
          moving: false,
          age_s: 2,
          age_ms: 2000,
          odds: [{ weapon: "cannon", percent: 82, p_permille: 820 }],
          cell: [18, 10],
        },
      ],
    });
    await tick();

    const wilcoBtn = screen.getByRole("button", { name: "WILCO" }) as HTMLButtonElement;
    expect(wilcoBtn.disabled).toBe(true);
    expect(wilcoBtn.getAttribute("aria-pressed")).toBe("false");
    expect(wilcoBtn.title).toBe("Vehicle destroyed");

    const volleyBtn = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyBtn.disabled).toBe(true);
    expect(volleyBtn.classList.contains("overheat-risk")).toBe(false);
    expect(volleyBtn.getAttribute("data-overheat-risk")).toBeNull();
    expect(volleyBtn.title).toBe("Vehicle destroyed");

    const wfToggle = screen.getByLabelText("weapons free toggle") as HTMLButtonElement;
    expect(wfToggle.disabled).toBe(true);
    expect(wfToggle.title).toBe("Vehicle destroyed");

    const armBtn = screen.getByLabelText("Arm cannon") as HTMLButtonElement;
    expect(armBtn.disabled).toBe(true);
    expect(armBtn.title).toBe("Vehicle destroyed");

    const fireBtn = document.querySelector(".weapon-btn") as HTMLButtonElement;
    expect(fireBtn.disabled).toBe(true);
    expect(fireBtn.title).toBe("Vehicle destroyed");

    const eventBtn = document.querySelector(".event-pill.clickable") as HTMLButtonElement | null;
    expect(eventBtn).not.toBeNull();
    expect(eventBtn?.disabled).toBe(true);
    expect(eventBtn?.getAttribute("aria-pressed")).toBe("false");
    expect(eventBtn?.title).toBe("Vehicle destroyed");

    const actionBar = screen.getByRole("toolbar", { name: "ground combat action bar" });
    const stopSlot = Array.from(actionBar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("All Stop"),
    ) as HTMLButtonElement;
    expect(stopSlot.disabled).toBe(true);
    expect(stopSlot.title).toContain("Vehicle destroyed");

    // Firing input event directly on disabled speed slider must not emit SPEED command
    const helmSpy = app.helm as unknown as ReturnType<typeof vi.fn>;
    helmSpy.mockClear();
    const slider = screen.getByLabelText("speed slider") as HTMLInputElement;
    await fireEvent.input(slider, { target: { value: "20" } });
    expect(helmSpy).not.toHaveBeenCalled();
  });

  it("Wave KL: Ground Target Dossier hides Hit/Best/Kill Shot and clears ready/overheat on cold reactor & wreck, and shows contextual tooltips", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as Record<string, unknown>;
    const baseContact = Array.isArray(raw.contacts) ? (raw.contacts[0] as Record<string, unknown>) : {};
    const baseWeapon = Array.isArray(raw.weapons) ? (raw.weapons[0] as Record<string, unknown>) : {};
    const contactWithCrit = {
      ...baseContact,
      designator: "B1",
      relation: "hostile",
      friendly: false,
      reads_dead: false,
      cell: [14, 10],
      bearing_deg: 90,
      range_m: 180,
      fatal: ["engine"],
      condition: { table: 0, letters: "rgggg", age_ms: 0 },
      odds: [{ weapon: "cannon", p_permille: 740, percent: 74 }],
    };

    // 1. Cold reactor: hides Hit %, Best, and Kill Shot; clears ready/overheat on weapon chip & Fire Best; tooltips explain reactor offline
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      lock_designator: "B1",
      lock_percent: 74,
      heat: { heat: 95, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, ready_in_ms: 0, rounds: 10, rounds_max: 20, heat_per_shot: 20 }],
      contacts: [contactWithCrit],
    });
    await tick();

    expect(document.querySelector(".dossier-odds")).toBeNull();
    expect(document.querySelector(".dossier-best")).toBeNull();
    expect(document.querySelector(".dossier-vital-crit")).toBeNull();
    const coldChip = document.querySelector(".wpn-odds-chip") as HTMLButtonElement | null;
    expect(coldChip?.classList.contains("ready")).toBe(false);
    const coldFireBest = screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement;
    expect(coldFireBest.disabled).toBe(true);
    expect(coldFireBest.classList.contains("overheat-risk")).toBe(false);
    expect(coldFireBest.getAttribute("data-ready")).toBe("false");
    expect(coldFireBest.title).toContain("Reactor offline");
    expect((screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement).title).toContain("Reactor offline");
    expect((screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement).title).toContain("Reactor offline");
    expect((screen.getByRole("button", { name: "Evade Break" }) as HTMLButtonElement).title).toContain("Reactor offline");

    // 2. Wrecked rig: hides Hit % and shows Vehicle destroyed tooltips on dossier fire & maneuver controls
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: true,
      lock_designator: "B1",
      lock_percent: 74,
      heat: { heat: 95, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, ready_in_ms: 0, rounds: 10, rounds_max: 20, heat_per_shot: 20 }],
      contacts: [contactWithCrit],
    });
    await tick();

    expect(document.querySelector(".dossier-odds")).toBeNull();
    expect((screen.getByRole("button", { name: "Fire cannon" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Face Target" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Flank L" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Break" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Evade Break" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
    expect((screen.getByRole("button", { name: "Intercept" }) as HTMLButtonElement).title).toBe("Vehicle destroyed");
  });

  it("Wave KW: unarmed hulls disable Fire Main, Fire All, and Fire Locked, show Unarmed/No Ammo focus cues, and surface Squad Engage destroyed tooltips", async () => {
    const { cockpit } = mount();
    const raw = json("cockpit_frame.json");
    const baseWeapon = (raw.weapons as Record<string, unknown>[])[0]!;
    cockpit.applyMap(json("arena_map.json"));

    // 1. Unarmed hull locked onto a live hostile: Fire Main, Fire All, and Fire Locked disable with Unarmed / No weapons mounted
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      lock_designator: "BA",
      lock_percent: 65,
      lock_range_m: 450,
      weapons: [],
    });
    await tick();

    const toolbar = screen.getByLabelText("ground combat action bar");
    expect(toolbar.textContent).toContain("Unarmed");
    expect(toolbar.textContent).not.toContain("65%");
    const slots = [...toolbar.querySelectorAll("button")];
    const fireMain = slots.find((b) => b.textContent?.includes("Fire Main")) as HTMLButtonElement;
    const fireAll = slots.find((b) => b.textContent?.includes("Fire All")) as HTMLButtonElement;
    expect(fireMain.disabled).toBe(true);
    expect(fireMain.title).toContain("No weapons mounted");
    expect(fireAll.disabled).toBe(true);
    expect(fireAll.title).toContain("No weapons mounted");

    const fireLocked = screen.getByRole("button", { name: "Fire Locked" }) as HTMLButtonElement;
    expect(fireLocked.disabled).toBe(true);
    expect(fireLocked.title).toBe("No weapons mounted");

    // 2. Armed hull with all weapons dry: action bar focus shows No Ammo instead of stale 65%
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      lock_designator: "BA",
      lock_percent: 65,
      lock_range_m: 450,
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
    });
    await tick();

    expect(toolbar.textContent).toContain("No Ammo");
    expect(toolbar.textContent).not.toContain("65%");

    // 3. Wrecked own hull gives Squad Engage a clear Vehicle destroyed tooltip
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: true,
      lock_designator: "BA",
    });
    await tick();

    const squadEngage = screen.getByRole("button", { name: "Squad Engage" }) as HTMLButtonElement;
    expect(squadEngage.disabled).toBe(true);
    expect(squadEngage.title).toBe("Vehicle destroyed");
  });

  it("Wave LB: hides Target Dossier Hit % and Kill Shot and disables weapons-free controls on unarmed or all-dry ground hulls", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as {
      weapons: Array<Record<string, unknown>>;
      contacts: Array<Record<string, unknown>>;
    };
    const baseWeapon = raw.weapons[0] ?? {};
    const criticalContact = {
      ...raw.contacts[0],
      designator: "BA",
      friendly: false,
      relation: "hostile",
      reads_dead: false,
      fatal: ["turret"],
      condition: { table: 0, bands: "grg", age_ms: 1000 },
    };

    // 1. Unarmed hull (weapons: []) hides Target Dossier Hit % and Kill Shot, and hides weapons-free controls
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: false,
      weapons_free: false,
      lock_designator: "BA",
      lock_percent: 72,
      lock_range_m: 320,
      rules: [],
      weapons: [],
      scan_tables: [["hull", "turret", "drive"]],
      contacts: [criticalContact],
    });
    await tick();

    expect(document.querySelector(".dossier-odds")).toBeNull();
    expect(screen.queryByLabelText("critical fatal section")).toBeNull();
    expect(screen.queryByLabelText("weapons free toggle")).toBeNull();

    // 2. Armed hull with all weapons dry hides Target Dossier Hit % and Kill Shot and disables weapons-free controls
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      weapons_free: false,
      lock_designator: "BA",
      lock_percent: 72,
      lock_range_m: 320,
      rules: [],
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
      scan_tables: [["hull", "turret", "drive"]],
      contacts: [criticalContact],
    });
    await tick();

    expect(document.querySelector(".dossier-odds")).toBeNull();
    expect(screen.queryByLabelText("critical fatal section")).toBeNull();
    const wfToggle = screen.getByLabelText("weapons free toggle") as HTMLButtonElement;
    const wfSelect = screen.getByLabelText("weapons free weapon") as HTMLSelectElement;
    const wfSlider = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    expect(wfToggle.disabled).toBe(true);
    expect(wfToggle.title).toBe("All weapons out of ammo");
    expect(wfSelect.disabled).toBe(true);
    expect(wfSlider.disabled).toBe(true);
  });

  it("Wave LE: guards Ground Combat Action Bar Weapons Hold/Free and auto-fire arming when cold, unarmed, or all-dry", async () => {
    const { cockpit, app } = await seated();
    const helmMock = app.helm as ReturnType<typeof vi.fn>;
    const raw = json("cockpit_frame.json") as {
      weapons: Array<Record<string, unknown>>;
    };
    const baseWeapon = raw.weapons[0] ?? {};

    const findGateBtn = () => {
      const bar = screen.getByLabelText("ground combat action bar");
      return Array.from(bar.querySelectorAll("button")).find((b) =>
        /Weapons (Hold|Free)/i.test(b.textContent ?? ""),
      ) as HTMLButtonElement | undefined;
    };

    // 1. Cold reactor disables Weapons Hold/Free in action bar AND disables arming new auto-fire rules
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      armed: true,
      weapons_free: true,
      rules: [],
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12 }],
    });
    await tick();

    const gateCold = findGateBtn();
    expect(gateCold).toBeTruthy();
    expect(gateCold!.disabled).toBe(true);
    expect(gateCold!.textContent).toContain("Cold");
    const wfToggleCold = screen.getByLabelText("weapons free toggle") as HTMLButtonElement;
    const wfSelectCold = screen.getByLabelText("weapons free weapon") as HTMLSelectElement;
    const wfSliderCold = screen.getByLabelText("weapons free odds") as HTMLInputElement;
    expect(wfToggleCold.disabled).toBe(true);
    expect(wfToggleCold.title).toContain("Reactor offline");
    expect(wfSelectCold.disabled).toBe(true);
    expect(wfSliderCold.disabled).toBe(true);
    helmMock.mockClear();
    await fireEvent.click(wfToggleCold);
    expect(helmMock).not.toHaveBeenCalled();

    // 2. Unarmed hull disables Weapons Hold/Free in action bar with Unarmed badge
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: false,
      weapons_free: false,
      rules: [],
      weapons: [],
    });
    await tick();

    const gateUnarmed = findGateBtn();
    expect(gateUnarmed).toBeTruthy();
    expect(gateUnarmed!.disabled).toBe(true);
    expect(gateUnarmed!.textContent).toContain("Unarmed");

    // 3. All-dry armed hull disables Weapons Hold/Free in action bar with Dry badge
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      weapons_free: true,
      rules: [],
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
    });
    await tick();

    const gateDry = findGateBtn();
    expect(gateDry).toBeTruthy();
    expect(gateDry!.disabled).toBe(true);
    expect(gateDry!.textContent).toContain("Dry");

    // 4. Online armed loaded hull restores Weapons Hold/Free & auto-fire arming
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      weapons_free: true,
      rules: [],
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12 }],
    });
    await tick();

    const gateLive = findGateBtn();
    expect(gateLive).toBeTruthy();
    expect(gateLive!.disabled).toBe(false);
    expect((screen.getByLabelText("weapons free toggle") as HTMLButtonElement).disabled).toBe(false);
  });

  it("Wave LG: guards per-weapon Arm button, Best highlight, and ready state when reactor is cold or starting", async () => {
    const { cockpit, app } = await seated();
    const helmMock = app.helm as ReturnType<typeof vi.fn>;
    const raw = json("cockpit_frame.json") as {
      weapons: Array<Record<string, unknown>>;
    };
    const baseWeapon = raw.weapons[0] ?? {};

    // 1. Cold reactor: unarmed weapon disables Arm button, clears Best pill & data-ready; already-armed weapon keeps Disarm enabled
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      armed: true,
      weapons_free: true,
      rules: [{ slot: 2, rule: { action: "fire", weapon: "laser" } }],
      weapons: [
        { ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, armed: null },
        { ...baseWeapon, id: "laser", ready: true, rounds: 0, rounds_max: 0, armed: { slot: 2, when: { odds_gte: 60 } } },
      ],
    });
    await tick();

    const armCannon = screen.getByRole("button", { name: "Arm cannon" }) as HTMLButtonElement;
    const disarmLaser = screen.getByRole("button", { name: "Disarm laser" }) as HTMLButtonElement;
    expect(armCannon.disabled).toBe(true);
    expect(armCannon.title).toContain("Reactor offline");
    expect(disarmLaser.disabled).toBe(false);
    expect(screen.queryByLabelText(/^recommended best weapon /)).toBeNull();
    const wpnBtnsCold = Array.from(document.querySelectorAll(".weapon-btn")) as HTMLButtonElement[];
    expect(wpnBtnsCold.length).toBe(2);
    expect(wpnBtnsCold.every((b) => b.getAttribute("data-ready") === "false")).toBe(true);
    helmMock.mockClear();
    await fireEvent.click(armCannon);
    expect(helmMock).not.toHaveBeenCalled();

    // 2. Online reactor restores Arm cannon button & data-ready="true"
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      weapons_free: true,
      rules: [],
      weapons: [
        { ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, armed: null },
      ],
    });
    await tick();

    const armCannonLive = screen.getByRole("button", { name: "Arm cannon" }) as HTMLButtonElement;
    expect(armCannonLive.disabled).toBe(false);
    const wpnBtnLive = document.querySelector(".weapon-btn") as HTMLButtonElement;
    expect(wpnBtnLive.getAttribute("data-ready")).toBe("true");
  });

  it("Wave LI: thermal telemetry omits phantom volley overheat and weapon readiness pill shows Reactor offline/starting/Offline", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as {
      weapons: Array<Record<string, unknown>>;
    };
    const baseWeapon = raw.weapons[0] ?? {};

    // 1. Cold reactor with high heat & ready weapons: no +volley overheat projection, pill says Reactor offline
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      armed: true,
      heat: { heat: 90, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, heat_per_shot: 25 }],
    });
    await tick();

    expect(screen.getByLabelText("thermal telemetry").textContent).not.toContain("volley");
    expect(screen.getByLabelText("weapon readiness summary").textContent?.trim()).toBe("Reactor offline");
    expect((screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement).getAttribute("data-overheat-risk")).toBeNull();

    // 2. Starting reactor: pill says Reactor starting and no volley projection
    cockpit.applyFrame({
      ...raw,
      power: "starting",
      wreck: false,
      armed: true,
      heat: { heat: 90, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, heat_per_shot: 25 }],
    });
    await tick();

    expect(screen.getByLabelText("thermal telemetry").textContent).not.toContain("volley");
    expect(screen.getByLabelText("weapon readiness summary").textContent?.trim()).toBe("Reactor starting");

    // 3. Wrecked hull: pill says Offline and no volley projection
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: true,
      armed: true,
      heat: { heat: 90, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, heat_per_shot: 25 }],
    });
    await tick();

    expect(screen.getByLabelText("thermal telemetry").textContent).not.toContain("volley");
    expect(screen.getByLabelText("weapon readiness summary").textContent?.trim()).toBe("Offline");

    // 4. Online armed hull restores volley projection & numeric readiness summary
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      heat: { heat: 90, max: 100, overheated: false },
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12, heat_per_shot: 25 }],
    });
    await tick();

    expect(screen.getByLabelText("thermal telemetry").textContent).toContain("+25 volley");
    expect(screen.getByLabelText("weapon readiness summary").textContent).toContain("1/1 ready");
  });

  it("Wave LK: throttle gauge, scope ECM, motor/posture pills, and weapons-free rule controls guard wreck, cold/starting reactor, and unarmed hulls", async () => {
    const { cockpit } = await seated();
    const raw = json("cockpit_frame.json") as {
      weapons: Array<Record<string, unknown>>;
    };
    const baseWeapon = raw.weapons[0] ?? {};

    // 1. Cold reactor with ECM on & nonzero speed: throttle shows Reactor Offline, scope drops ECM Jamming
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      armed: true,
      immobile: false,
      speed_kph: 30,
      scope: "hostile",
      ecm: "on",
      motor: { goal: "B", outcome: null, goal_cell: [12, 12] },
      posture: "guard",
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 10, rounds_max: 12 }],
    });
    await tick();

    expect(screen.getByLabelText("ground throttle gauge").textContent).toContain("Reactor Offline");
    expect(screen.getByLabelText("ground throttle gauge").getAttribute("data-gear")).toBe("immobile");
    expect(screen.getByLabelText("sensor scope and ecm posture").textContent).toBe("Scope: Hostile");

    // 2. Starting reactor: throttle shows Reactor Starting and scope omits ECM Jamming
    cockpit.applyFrame({
      ...raw,
      power: "starting",
      wreck: false,
      armed: true,
      speed_kph: 30,
      scope: "hostile",
      ecm: "on",
    });
    await tick();

    expect(screen.getByLabelText("ground throttle gauge").textContent).toContain("Reactor Starting");
    expect(screen.getByLabelText("sensor scope and ecm posture").textContent).toBe("Scope: Hostile");

    // 3. Wrecked hull: throttle shows Wrecked, scope omits ECM Jamming, motor & posture pills hidden
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: true,
      armed: true,
      speed_kph: 30,
      scope: "hostile",
      ecm: "on",
      motor: { goal: "B", outcome: null, goal_cell: [12, 12] },
      posture: "guard",
    });
    await tick();

    expect(screen.getByLabelText("ground throttle gauge").textContent).toContain("Wrecked");
    expect(screen.getByLabelText("sensor scope and ecm posture").textContent).toBe("Scope: Hostile");
    expect(screen.queryByLabelText("ground autopilot motor status")).toBeNull();
    expect(screen.queryByLabelText("ground hull posture")).toBeNull();

    // 4. All-dry hull disables weapons-free toggle, select, odds slider, and odds presets with contextual tooltip; unarmed hull omits weapons-free deck
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      rules: [],
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
    });
    await tick();

    const wfToggle = screen.getByRole("button", { name: "weapons free toggle" }) as HTMLButtonElement;
    expect(wfToggle.disabled).toBe(true);
    expect(wfToggle.title).toBe("All weapons out of ammo");
    expect((screen.getByLabelText("weapons free weapon") as HTMLSelectElement).disabled).toBe(true);
    expect((screen.getByLabelText("weapons free odds") as HTMLInputElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "60%" }) as HTMLButtonElement).disabled).toBe(true);

    const { weapons: _omitWeapons, ...unarmedRaw } = raw as Record<string, unknown>;
    cockpit.applyFrame({
      ...unarmedRaw,
      power: "online",
      wreck: false,
      rules: [],
    });
    await tick();

    expect(screen.queryByRole("button", { name: "weapons free toggle" })).toBeNull();
  });

  it("Wave LO: Ground Cockpit disables EMCON & Assault on cold/starting/dry rigs and clears stale Ambush/Motor active states", async () => {
    const { cockpit, app } = await seated();
    const helmMock = vi.mocked(app.helm);
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    const baseWeapon = (raw.weapons as Array<Record<string, unknown>>)[0]!;

    // 1. Cold reactor with ECM on & parked speed_kph=0: EMCON disabled & unpressed, Assault disabled, Ambush not active
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      immobile: false,
      speed_kph: 0,
      ecm: "on",
      weapons_free: false,
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 8, rounds_max: 12 }],
    });
    await tick();

    const emconBtn = screen.getByRole("button", { name: "EMCON" }) as HTMLButtonElement;
    expect(emconBtn.disabled).toBe(true);
    expect(emconBtn.getAttribute("aria-pressed")).toBe("false");
    expect(emconBtn.title).toContain("Reactor offline");

    const ambushBtn = screen.getByRole("button", { name: "Ambush" }) as HTMLButtonElement;
    const assaultBtn = screen.getByRole("button", { name: "Assault" }) as HTMLButtonElement;
    expect(ambushBtn.getAttribute("aria-pressed")).toBe("false");
    expect(assaultBtn.disabled).toBe(true);
    expect(assaultBtn.getAttribute("aria-pressed")).toBe("false");
    expect(assaultBtn.title).toContain("Reactor offline");

    const bar = screen.getByLabelText("ground combat action bar");
    const coldBarEmcon = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("ECM / EMCON"),
    ) as HTMLButtonElement;
    expect(coldBarEmcon.disabled).toBe(true);
    expect(coldBarEmcon.textContent).toContain("Cold");

    // 2. Starting reactor shows Boot badge on quick action and keeps EMCON & Assault disabled
    cockpit.applyFrame({
      ...raw,
      power: "starting",
      wreck: false,
      immobile: false,
      speed_kph: 0,
      ecm: "on",
      weapons_free: true,
      weapons: [{ ...baseWeapon, id: "cannon", ready: true, rounds: 8, rounds_max: 12 }],
    });
    await tick();

    expect((screen.getByRole("button", { name: "EMCON" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Assault" }) as HTMLButtonElement).disabled).toBe(true);
    const bootBarEmcon = Array.from(bar.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("ECM / EMCON"),
    ) as HTMLButtonElement;
    expect(bootBarEmcon.disabled).toBe(true);
    expect(bootBarEmcon.textContent).toContain("Boot");

    // 3. Online reactor with all-dry weapons & immobile chassis: EMCON re-enabled, Assault still disabled & unpressed, Drive Off not active
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      immobile: true,
      speed_kph: 0,
      ecm: "on",
      weapons_free: true,
      motor: { goal: "B", outcome: null },
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
    });
    await tick();

    const onlineEmcon = screen.getByRole("button", { name: "EMCON" }) as HTMLButtonElement;
    expect(onlineEmcon.disabled).toBe(false);
    expect(onlineEmcon.getAttribute("aria-pressed")).toBe("true");
    const dryAssault = screen.getByRole("button", { name: "Assault" }) as HTMLButtonElement;
    expect(dryAssault.disabled).toBe(true);
    expect(dryAssault.getAttribute("aria-pressed")).toBe("false");
    expect(dryAssault.title).toBe("All weapons out of ammo");
    helmMock.mockClear();
    await fireEvent.click(dryAssault);
    expect(helmMock).not.toHaveBeenCalled();
  });

  it("Wave LS: Ground Cockpit keeps Hull Posture usable on ROM (B-141), hides dossier range advice on cold/dry hulls, and shows out-of-ammo weapon chip tooltip", async () => {
    const { cockpit, app } = await seated();
    const helmMock = vi.mocked(app.helm);
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    const baseWeapon = (raw.weapons as Array<Record<string, unknown>>)[0]!;

    // 1. Review B-141: Server `posture::order` does not gate MIND POSTURE on ROM; Return is active/disabled (current posture), Guard/Hold remain clickable
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      posture: "return",
      mind: {
        name: "Aegis",
        class: "0",
        core: "rom",
        off: true,
        active: 0,
        profiles: ["Assault", "Defend"],
        sealed_rules: [],
        channels: [],
      },
    });
    await tick();

    const retBtn = screen.getByRole("button", { name: "Return" }) as HTMLButtonElement;
    const guardBtn = screen.getByRole("button", { name: "Guard" }) as HTMLButtonElement;
    const holdBtn = screen.getByRole("button", { name: "Hold Position" }) as HTMLButtonElement;
    expect(retBtn.disabled).toBe(true);
    expect(retBtn.getAttribute("aria-pressed")).toBe("true");
    expect(guardBtn.disabled).toBe(false);
    expect(holdBtn.disabled).toBe(false);

    helmMock.mockClear();
    await fireEvent.click(guardBtn);
    expect(helmMock).toHaveBeenCalledWith("MIND POSTURE guard");

    // 2. Cold reactor hides dossier-range-advice
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      lock_designator: "BA",
      lock_range_m: 450,
    });
    await tick();
    expect(document.querySelector(".dossier-range-advice")).toBeNull();

    // 3. Online reactor with one dry weapon shows "<id> out of ammo" tooltip on the disabled odds chip, and all-dry hides range advice
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      lock_designator: "BA",
      lock_range_m: 450,
      weapons: [{ ...baseWeapon, id: "cannon", ready: false, rounds: 0, rounds_max: 12 }],
    });
    await tick();
    expect(document.querySelector(".dossier-range-advice")).toBeNull();
    const dryChip = document.querySelector(".wpn-odds-chip.dry") as HTMLButtonElement | null;
    expect(dryChip).not.toBeNull();
    expect(dryChip!.disabled).toBe(true);
    expect(dryChip!.title).toBe("cannon out of ammo");
  });

  it("Wave LT: Ground Cockpit suppresses Volley overheat-risk chrome on cold reactor or friendly lock, and guards disabled alert/motor clicks", async () => {
    const { cockpit, app } = await seated();
    const helmMock = vi.mocked(app.helm);
    const raw = JSON.parse(JSON.stringify(cockpit.frame)) as Record<string, unknown>;
    const baseWeapon = (raw.weapons as Array<Record<string, unknown>>)[0]!;
    const hotWeapon = { ...baseWeapon, id: "beam", ready: true, ready_in_ms: 0, heat_per_shot: 30, rounds: 10, rounds_max: 10 };

    // 0. Online hostile lock with high heat flags overheat-risk
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      heat: { heat: 80, max: 100, overheated: false },
      weapons: [hotWeapon],
    });
    await tick();
    const volleyHot = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyHot.disabled).toBe(false);
    expect(volleyHot.classList.contains("overheat-risk")).toBe(true);
    expect(volleyHot.getAttribute("data-overheat-risk")).toBe("true");

    // 1. Cold reactor suppresses Volley overheat-risk styling and shows reactor tooltip on Hold Here
    cockpit.applyFrame({
      ...raw,
      power: "off",
      wreck: false,
      armed: true,
      heat: { heat: 80, max: 100, overheated: false },
      weapons: [hotWeapon],
      motor: { goal: "B", outcome: null },
    });
    await tick();

    const volleyCold = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyCold.disabled).toBe(true);
    expect(volleyCold.classList.contains("overheat-risk")).toBe(false);
    expect(volleyCold.getAttribute("data-overheat-risk")).toBeNull();

    const holdHereCold = screen.getByRole("button", { name: "Hold Here" }) as HTMLButtonElement;
    expect(holdHereCold.disabled).toBe(true);
    expect(holdHereCold.title).toBe("Reactor offline — click Startup");

    // 2. Online reactor with friendly target locked suppresses Volley overheat-risk chrome
    const baseContact = (raw.contacts as Array<Record<string, unknown>>)[0]!;
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      heat: { heat: 80, max: 100, overheated: false },
      lock_designator: "A2",
      contacts: [
        ...(raw.contacts as Array<Record<string, unknown>>),
        {
          ...baseContact,
          designator: "A2",
          party: raw.party ?? "R",
          relation: "friendly",
          friendly: true,
          reads_dead: false,
        },
      ],
      weapons: [hotWeapon],
    });
    await tick();

    const volleyAlly = screen.getByRole("button", { name: "Volley" }) as HTMLButtonElement;
    expect(volleyAlly.disabled).toBe(true);
    expect(volleyAlly.classList.contains("overheat-risk")).toBe(false);
    expect(volleyAlly.getAttribute("data-overheat-risk")).toBeNull();

    // 3. Disabled ground alert button (already holding fire & stopped while overheated) emits zero commands on click
    cockpit.applyFrame({
      ...raw,
      power: "online",
      wreck: false,
      armed: true,
      weapons_free: false,
      speed_kph: 0,
      heat: { heat: 95, max: 100, overheated: true },
      weapons: [hotWeapon],
    });
    await tick();

    const alertBtn = document.querySelector(".alert-action-btn") as HTMLButtonElement | null;
    expect(alertBtn).not.toBeNull();
    expect(alertBtn!.disabled).toBe(true);
    helmMock.mockClear();
    await fireEvent.click(alertBtn!);
    expect(helmMock).not.toHaveBeenCalled();
  });

  it("Review B-35 & B-36: plays ground notice audio across quiet frames and yields Tab when a button has focus", async () => {
    const { cockpit, focusComposer } = await seated();
    const raw = json("cockpit_frame.json");
    const audioMod = await import("$lib/tacsim/audio");
    const noticeSpy = vi.spyOn(audioMod.tacsimAudio, "playForGroundCombatNotice");

    // Seed match on a quiet frame, then arrive with a notice, then a quiet frame, then another notice
    cockpit.applyFrame({ ...raw, match: 910, t_ms: 1000, notices: [] });
    await tick();
    noticeSpy.mockClear();

    cockpit.applyFrame({
      ...raw,
      match: 910,
      t_ms: 2000,
      notices: [{ kind: "hit", designator: "BA" }],
    });
    await tick();
    expect(noticeSpy).toHaveBeenCalledWith("hit");

    // Quiet frame must not reset match hydration marker
    noticeSpy.mockClear();
    cockpit.applyFrame({ ...raw, match: 910, t_ms: 3000, notices: [] });
    await tick();
    expect(noticeSpy).not.toHaveBeenCalled();

    cockpit.applyFrame({
      ...raw,
      match: 910,
      t_ms: 4000,
      notices: [{ kind: "kill", designator: "BA" }],
    });
    await tick();
    expect(noticeSpy).toHaveBeenCalledWith("kill");
    noticeSpy.mockRestore();

    // Review B-36: Pressing Tab while a cockpit button has focus must NOT hijack focus or send lock
    const anyBtn = screen.getAllByRole("button").find((b) => !(b as HTMLButtonElement).disabled)!;
    anyBtn.focus();
    focusComposer.mockClear();
    const tabEv = new KeyboardEvent("keydown", { key: "Tab", cancelable: true, bubbles: true });
    anyBtn.dispatchEvent(tabEv);
    await tick();
    expect(tabEv.defaultPrevented).toBe(false);
    expect(focusComposer).not.toHaveBeenCalled();
  });

  it("shows the time left of the match, counts it on without a frame, and warns twice", async () => {
    vi.useFakeTimers();
    try {
      const { cockpit } = mount();
      const clock = () => screen.queryByLabelText("time left in the match");
      const after = async (ms: number) => {
        await vi.advanceTimersByTimeAsync(ms);
        const pill = clock()!;
        const tone = pill.classList.contains("danger") ? "danger" : pill.classList.contains("warn") ? "warn" : "";
        return [pill.textContent, tone];
      };
      cockpit.applyFrame({ ...json("cockpit_frame.json"), time_left_ms: 136_000 });
      await tick();
      expect(await after(0)).toEqual(["TIME LEFT 02:16", ""]);
      expect(await after(16_000)).toEqual(["TIME LEFT 02:00", "warn"]);
      expect(await after(90_000)).toEqual(["TIME LEFT 00:30", "danger"]);
      expect(await after(60_000)).toEqual(["TIME LEFT 00:00", "danger"]);

      cockpit.applyFrame(json("cockpit_frame.json"));
      await tick();
      expect(clock(), "a field has no time limit").toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });
});

