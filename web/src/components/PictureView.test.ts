// @vitest-environment jsdom
//
// PictureView mounted (doc 21a `X-02`): what the arrow keys hold is let go
// when their release can no longer be seen. The app is the picture's store
// and the one spy the view may reach for (`helm`). Fake timers drive the
// helm's repeats, the throttle's gap and the look's steps.
//
// And (doc 21a `X-04`) the picture drawn here, with the engine's module
// faked — a frame that never changes — and animation frames as timers: a
// fresh canvas gets that frame whether or not the picture changed.

//
// And (doc 21 cut G.12c) §7.3's keys on the committed fixture frame: the
// lines `w`, `s`, `x`, `f`, `g` and `t` send through `helm`, the `F1`
// prefill, the speed's coalescing window, and `v`'s overhead.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import PictureView from "./PictureView.svelte";
import { onlyReaches } from "./reach";
import { noOrders, withOrders } from "$lib/fixtures/bridgeOrders";
import { spaceOrderGate } from "$lib/tacsim/spaceOrders";
import { decodeCockpitFrame, type CockpitFrame } from "$lib/cockpit";
import type { GameApp } from "$lib/game.svelte";
import { ORDER_GAP_MS } from "$lib/helm";
import {
  LOOK_STEP_MS,
  PICTURE_PREF_KEY,
  SPEED_COALESCE_MS,
  swingLook,
  type PictureKind,
} from "$lib/picture";
import { LOCAL_FRAME_MS } from "$lib/pixel/local";
import {
  KIND_COCKPIT,
  KIND_DOCKING,
  KIND_HOLOTANK,
  KIND_ISO25D,
  KIND_OVERHEAD,
  KIND_SPACE_COCKPIT,
} from "$lib/pixel/wasm";
import { PictureStore } from "$lib/stores/picture.svelte";

/** The engine's module, faked: every render succeeds and hashes by camera kind
 * (`KIND_COCKPIT` vs `KIND_OVERHEAD` vs `KIND_ISO25D`), as an unchanged scene does. */
const fake = vi.hoisted(() => {
  let kind = 1;
  return {
    resetKind: () => {
      kind = 1;
    },
    module: {
      setKind: (k: number) => {
        kind = k;
        return true;
      },
      feed: () => true,
      render: () => true,
      hash: () =>
        kind === 2
          ? "overhead frame"
          : kind === 6
            ? "iso25d frame"
            : kind === 7
              ? "holotank frame"
              : kind === 8
                ? "space cockpit frame"
                : kind === 9
                  ? "docking frame"
                  : "cockpit frame",
      image: () => ({ width: 1, height: 1, data: new Uint8ClampedArray(4) }),
      pixels: () => new Uint8Array(0),
      reset: () => {},
    },
  };
});

vi.mock("$lib/pixel/local", async (importOriginal) => {
  const orig = await importOriginal<typeof import("$lib/pixel/local")>();
  return {
    ...orig,
    localCapable: () => true,
    pixelModule: () => Promise.resolve(fake.module),
  };
});

/** The fixture tank's heading, so a tap is `HEADING 44` or `46`, a held turn
 * swings on from 45, and a stop where nothing turned is `HEADING 45`. */
const HEADING = 45;

function mount(
  cockpit: CockpitFrame | null = null,
  extraProps: { targetTerrainCover?: string | null; mayFire?: () => boolean } = {},
  picture = new PictureStore(),
): {
  picture: PictureStore;
  helm: ReturnType<typeof vi.fn>;
  prefill: ReturnType<typeof vi.fn>;
  frame: HTMLElement;
  unmount: () => void;
} {
  const helm = vi.fn();
  const prefill = vi.fn();
  // Doc 21 cut G.3c: the picture reads its own store and orders through
  // `helm`, the one send the cockpit tab makes; nothing else (no `submit`; the
  // gateway is asked for no picture, doc 21 cut G.8). Every mount enforces it. `chart`
  // too, read-only: SF.18's space views draw the sky chart's frame behind
  // the ship, reached through a cast (`(app as { chart?… }).chart`) that the
  // source probe this replaces could not see (doc 43 cut TS.19).
  // An order of the bridge asks `mayOrder` first, which says why when it is off (CL.8e).
  const mayOrder = (line: string) => !spaceOrderGate(picture.spaceCockpitData, line).disabled;
  const { app } = onlyReaches({ picture, helm, mayOrder } as unknown as GameApp, [
    "picture",
    "helm",
    "mayOrder",
    "chart",
  ]);
  const { unmount } = render(PictureView, {
    props: { app, headingDeg: HEADING, frame: cockpit, prefill, ...extraProps },
  });
  return { picture, helm, prefill, frame: screen.getByRole("application"), unmount };
}

/** The committed fixture frame (BA locked; contacts BA hostile 450 m, RB
 * friendly 100 m, X3 and X4 unidentified at 200 and 600 m), at rest, with
 * G.12a's keys as given. */
function fixtureFrame(over: Record<string, unknown> = {}): CockpitFrame {
  const raw = JSON.parse(
    readFileSync(resolve(process.cwd(), "src/lib/fixtures/cockpit/cockpit_frame.json"), "utf8"),
  ) as Record<string, unknown>;
  return decodeCockpitFrame({ ...raw, speed_kph: 0, ...over })!;
}

/** The page's visibility, as the view reads it, and the event that says it
 * changed. */
function setVisibility(state: "visible" | "hidden"): void {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
  document.dispatchEvent(new Event("visibilitychange"));
}

beforeEach(() => {
  vi.useFakeTimers();
  fake.resetKind();
  localStorage.setItem(PICTURE_PREF_KEY, "on");
});

afterEach(() => {
  // The stubs first (they were put over the fake timers' own globals), the
  // real timers after, so nothing of the fake clock is left behind.
  vi.unstubAllGlobals();
  vi.useRealTimers();
  localStorage.removeItem(PICTURE_PREF_KEY);
  localStorage.removeItem("rustmush.pictureHd");
  delete (document as { visibilityState?: unknown }).visibilityState;
});

describe("PictureView mounted: a held key is let go when its release cannot be seen", () => {
  it("orders the turn while the arrow is down, a little ahead of the picture", async () => {
    const { picture, helm, frame } = mount();
    await tick();
    expect(picture.on).toBe(true);
    await fireEvent.keyDown(frame, { key: "ArrowLeft" });
    // The press orders the tap's one degree (doc 21 cut G.4b)…
    expect(helm.mock.calls).toEqual([["HEADING 44 QUIET"]]);
    // …and every gap the heading the picture will show a gap on: 2.5° swung
    // and 7.5° ahead, then 10° swung and 7.5° ahead.
    vi.advanceTimersByTime(ORDER_GAP_MS);
    expect(helm.mock.calls).toEqual([["HEADING 44 QUIET"], ["HEADING 35 QUIET"]]);
    vi.advanceTimersByTime(ORDER_GAP_MS);
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 28 QUIET"]);
    // The release orders the heading the picture shows, ten degrees round.
    await fireEvent.keyUp(frame, { key: "ArrowLeft" });
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 35 QUIET"]);
    vi.advanceTimersByTime(ORDER_GAP_MS * 20);
    expect(helm.mock.calls).toHaveLength(4);
  });

  it("stops the turn when the page goes hidden, and orders nothing more", async () => {
    const { picture, helm, frame } = mount();
    await tick();
    await fireEvent.keyDown(frame, { key: "ArrowRight" });
    vi.advanceTimersByTime(ORDER_GAP_MS * 2);
    expect(helm.mock.calls).toEqual([
      ["HEADING 46 QUIET"],
      ["HEADING 55 QUIET"],
      ["HEADING 63 QUIET"],
    ]);
    setVisibility("hidden");
    await tick();
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 55 QUIET"]);
    // The release of the arrow, out of sight, changes nothing; nor do the
    // orders the hold would have gone on to give.
    vi.advanceTimersByTime(ORDER_GAP_MS * 20);
    await fireEvent.keyUp(frame, { key: "ArrowRight" });
    expect(helm.mock.calls).toHaveLength(4);
    // The picture itself is off while hidden and on again after.
    expect(picture.on).toBe(false);
    setVisibility("visible");
    await tick();
    expect(picture.on).toBe(true);
  });

  it("stops the turn when the window loses focus", async () => {
    const { helm, frame } = mount();
    await tick();
    await fireEvent.keyDown(frame, { key: "ArrowLeft" });
    vi.advanceTimersByTime(ORDER_GAP_MS * 2);
    window.dispatchEvent(new Event("blur"));
    await tick();
    expect(helm.mock.calls).toEqual([
      ["HEADING 44 QUIET"],
      ["HEADING 35 QUIET"],
      ["HEADING 28 QUIET"],
      ["HEADING 35 QUIET"],
    ]);
    vi.advanceTimersByTime(ORDER_GAP_MS * 20);
    expect(helm.mock.calls).toHaveLength(4);
  });

  it("lets go when torn down mid-turn, as a blur would", async () => {
    const { helm, frame, unmount } = mount();
    await tick();
    await fireEvent.keyDown(frame, { key: "ArrowLeft" });
    vi.advanceTimersByTime(ORDER_GAP_MS);
    expect(helm.mock.calls).toEqual([["HEADING 44 QUIET"], ["HEADING 35 QUIET"]]);
    unmount();
    // 2.5° round when it went: the stop is the nearest whole degree.
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 43 QUIET"]);
    // The helm's clock went with the view.
    vi.advanceTimersByTime(ORDER_GAP_MS * 20);
    expect(helm.mock.calls).toHaveLength(3);
  });

  it("turns one degree for a press let go at once, in the one line", async () => {
    const { helm, frame } = mount();
    await tick();
    await fireEvent.keyDown(frame, { key: "ArrowRight" });
    await fireEvent.keyUp(frame, { key: "ArrowRight" });
    vi.advanceTimersByTime(ORDER_GAP_MS * 20);
    expect(helm.mock.calls).toEqual([["HEADING 46 QUIET"]]);
  });

  it("stops the look's swing when the page goes hidden", async () => {
    const { picture, frame } = mount();
    await tick();
    await fireEvent.keyDown(frame, { key: "," });
    vi.advanceTimersByTime(LOOK_STEP_MS);
    const step = swingLook(0, -1, LOOK_STEP_MS);
    expect(picture.lookMdeg).toBe(step);
    setVisibility("hidden");
    await tick();
    // The swing stops; where the look stands is the viewer's own and is kept.
    expect(picture.lookMdeg).toBe(step);
    vi.advanceTimersByTime(LOOK_STEP_MS * 5);
    expect(picture.lookMdeg).toBe(step);
  });
});

describe("PictureView mounted: the cockpit's keys (doc 21 §7.3, cut G.12c)", () => {
  /** A key pressed on the picture; `false` when the view took it from the
   * browser (`preventDefault`). */
  async function press(el: HTMLElement, key: string, init: KeyboardEventInit = {}): Promise<boolean> {
    return fireEvent.keyDown(el, { key, ...init });
  }

  it("w from rest orders a tenth of the top speed at once, and shows it", async () => {
    const { helm, frame } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    expect(await press(frame, "w")).toBe(false);
    // The first step waits for nothing (the TUI's throttle).
    expect(helm.mock.calls).toEqual([["SPEED 6 QUIET"]]);
    vi.advanceTimersByTime(SPEED_COALESCE_MS * 4);
    expect(helm).toHaveBeenCalledTimes(1);
    await tick();
    expect(screen.getByLabelText("speed ordered").textContent).toBe("spd 0→6");
  });

  it("w from 58 kph clamps at the top speed", async () => {
    const { helm, frame } = mount(fixtureFrame({ speed_kph: 58, max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    await press(frame, "w");
    vi.advanceTimersByTime(SPEED_COALESCE_MS);
    expect(helm.mock.calls).toEqual([["SPEED 60 QUIET"]]);
  });

  it("steps from the frame's defaults when it predates the ceilings", async () => {
    // G.12a's fixture names the line tank's ceilings; a frame from before them does not.
    const { helm, frame } = mount(fixtureFrame({ max_speed_kph: undefined, reverse_kph: undefined }));
    await tick();
    await press(frame, "w");
    vi.advanceTimersByTime(SPEED_COALESCE_MS);
    expect(helm.mock.calls).toEqual([["SPEED 6 QUIET"]]);
  });

  it("s from rest goes into reverse a step at a time and floors at the reverse ceiling", async () => {
    const { helm, frame } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    for (let i = 0; i < 5; i++) {
      await press(frame, "s");
      vi.advanceTimersByTime(SPEED_COALESCE_MS);
    }
    expect(helm.mock.calls).toEqual([
      ["SPEED -6 QUIET"],
      ["SPEED -12 QUIET"],
      ["SPEED -18 QUIET"],
      ["SPEED -20 QUIET"],
      ["SPEED -20 QUIET"],
    ]);
  });

  it("a held w sends its first step at once and the rest a gap apart, the last value", async () => {
    const { helm, frame } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    await press(frame, "w");
    expect(helm.mock.calls).toEqual([["SPEED 6 QUIET"]]);
    // Two more inside the gap: one line when it closes, carrying both.
    vi.advanceTimersByTime(SPEED_COALESCE_MS / 5);
    await press(frame, "w", { repeat: true });
    vi.advanceTimersByTime(SPEED_COALESCE_MS / 5);
    await press(frame, "w", { repeat: true });
    expect(helm).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(SPEED_COALESCE_MS);
    expect(helm.mock.calls).toEqual([["SPEED 6 QUIET"], ["SPEED 18 QUIET"]]);
    vi.advanceTimersByTime(SPEED_COALESCE_MS * 4);
    expect(helm).toHaveBeenCalledTimes(2);
  });

  it("x orders SPEED 0 at once, drops a waiting step, and leaves the heading alone", async () => {
    const { helm, frame } = mount(fixtureFrame({ speed_kph: 30, max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    await press(frame, "w");
    await press(frame, "w", { repeat: true });
    await press(frame, "x");
    // The second step was still waiting: it is dropped, and no HEADING is sent.
    expect(helm.mock.calls).toEqual([["SPEED 36 QUIET"], ["SPEED 0 QUIET"]]);
    vi.advanceTimersByTime(SPEED_COALESCE_MS * 4);
    expect(helm).toHaveBeenCalledTimes(2);
    await tick();
    expect(screen.getByLabelText("speed ordered").textContent).toBe("spd 30→0");
  });

  it("x lets go a held turn where the picture stands", async () => {
    const { helm, frame } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    await press(frame, "d");
    vi.advanceTimersByTime(500);
    await press(frame, "x");
    expect(helm.mock.calls.at(-2)).toEqual(["SPEED 0 QUIET"]);
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 55 QUIET"]);
    const sent = helm.mock.calls.length;
    // The turn is over: the key still down orders nothing more.
    vi.advanceTimersByTime(ORDER_GAP_MS * 8);
    expect(helm).toHaveBeenCalledTimes(sent);
  });

  it("a capital is its own key, never its lower case's alias", async () => {
    const { helm, prefill, frame } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    for (const key of ["W", "S", "A", "D", "X", "G", "Q", "E", "C", "V"]) {
      expect(await press(frame, key, { shiftKey: true }), key).toBe(true);
    }
    vi.advanceTimersByTime(SPEED_COALESCE_MS * 4);
    expect(helm).not.toHaveBeenCalled();
    expect(prefill).not.toHaveBeenCalled();
  });

  it("f under hold orders FIRE FREE, and the header says HOLD", async () => {
    const { helm, frame } = mount(fixtureFrame({ weapons_free: false }));
    await tick();
    expect(screen.getByText("weapons HOLD")).toBeTruthy();
    await press(frame, "f");
    expect(helm.mock.calls).toEqual([["FIRE FREE"]]);
    // The flip is assumed until the next frame: the header follows, and a
    // second press sends the other verb, not the same one twice.
    await tick();
    expect(screen.getByText("weapons free")).toBeTruthy();
    await press(frame, "f");
    expect(helm.mock.calls).toEqual([["FIRE FREE"], ["FIRE HOLD"]]);
  });

  it("n scans the lock, z and P start up, m flips EMCON on a rig with the pod", async () => {
    const { helm, frame } = mount(fixtureFrame({ ecm: "on" }));
    await tick();
    await press(frame, "n");
    await press(frame, "z");
    await press(frame, "P", { shiftKey: true });
    await press(frame, "m");
    await press(frame, "m");
    expect(helm.mock.calls).toEqual([["SCAN BA"], ["STARTUP"], ["STARTUP"], ["EMCON off"], ["EMCON on"]]);
  });

  it("n scans the lock just asked for, and m is nothing without the pod", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "m");
    expect(helm).not.toHaveBeenCalled();
    await press(frame, "t");
    await press(frame, "n");
    expect(helm.mock.calls).toEqual([["LOCK X3"], ["SCAN X3"]]);
  });

  it("l arms the standing lock rule and removes the slot the frame shows, never a guessed one", async () => {
    const bare = mount(fixtureFrame({ rules: [] }));
    await tick();
    await press(bare.frame, "l");
    expect(bare.helm.mock.calls).toEqual([["LOCK nearest WHEN nolock"]]);
    // No frame has shown the rule's slot yet: the disarm names none.
    await press(bare.frame, "l");
    expect(bare.helm).toHaveBeenCalledTimes(1);
    bare.unmount();

    const lockRule = { slot: 3, rule: { action: "lock" }, text: "locks the nearest contact" };
    const held = mount(fixtureFrame({ rules: [lockRule] }));
    await tick();
    await press(held.frame, "l");
    expect(held.helm.mock.calls).toEqual([["MIND RULE 3 OFF"]]);
  });

  it("F removes the fire slots the frame shows, and arms one under an open gate", async () => {
    // The fixture's cannon holds a fire rule in slot 1.
    const held = mount(fixtureFrame());
    await tick();
    await press(held.frame, "F", { shiftKey: true });
    expect(held.helm.mock.calls).toEqual([["MIND RULE 1 OFF"]]);
    held.unmount();

    const bare = mount(fixtureFrame({ rules: [], weapons_free: false }));
    await tick();
    await press(bare.frame, "F", { shiftKey: true });
    expect(bare.helm.mock.calls).toEqual([["FIRE FREE"], ["FIRE ALL WHEN odds >= 60 AND target = best_hostile"]]);
    // Disarmed again before a frame gave it a slot: the one disarm that reaches it.
    await press(bare.frame, "F", { shiftKey: true });
    expect(bare.helm.mock.calls.at(-1)).toEqual(["FIRE ALL OFF"]);
  });

  it("y and N answer the detachment's order, and nothing without one", async () => {
    const none = mount(fixtureFrame());
    await tick();
    await press(none.frame, "y");
    await press(none.frame, "N", { shiftKey: true });
    expect(none.helm).not.toHaveBeenCalled();
    none.unmount();

    const detachment = {
      id: "7",
      revision: "2",
      term: "3",
      leader_slot: 1,
      slots: [{ slot: 1, callsign: "RA", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:7:2:3 1 " }],
      all_order_prefill: "ORDER DT:7:2:3 ALL ",
      my_order: { sequence: "9", from: "Aster", objective: "hold", response: null },
      wilco_command: "WILCO DT:7:2 9",
      negative_command: "NEGATIVE DT:7:2 9",
    };
    const { helm, frame } = mount(fixtureFrame({ detachment }));
    await tick();
    await press(frame, "y");
    await press(frame, "N", { shiftKey: true });
    expect(helm.mock.calls).toEqual([["WILCO DT:7:2 9"], ["NEGATIVE DT:7:2 9"]]);
  });

  it("f with the key missing reads free and orders FIRE HOLD", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    expect(screen.getByText("weapons free")).toBeTruthy();
    await press(frame, "f");
    expect(helm.mock.calls).toEqual([["FIRE HOLD"]]);
  });

  it("says RANGE in the header on a range and nothing on a skirmish (16c Q-PT1)", async () => {
    const skirmish = mount(fixtureFrame());
    await tick();
    expect(screen.queryByLabelText("match mode")).toBeNull();
    skirmish.unmount();
    mount(fixtureFrame({ mode: "range" }));
    await tick();
    expect(screen.getByLabelText("match mode").textContent).toBe("RANGE");
  });

  it("g orders the volley", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "g");
    expect(helm.mock.calls).toEqual([["FIRE ALL"]]);
  });

  it("Shift+1..Shift+4 (!, @, #, $) and quick-fire buttons fire individual weapon slots", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "!", { shiftKey: true });
    await press(frame, "@", { shiftKey: true });
    await press(frame, "#", { shiftKey: true });
    expect(helm.mock.calls).toEqual([["FIRE cannon"], ["FIRE machine_gun"]]);
    const slotBtn = screen.getByRole("button", { name: "1:cannon" });
    await fireEvent.click(slotBtn);
    expect(helm.mock.calls.at(-1)).toEqual(["FIRE cannon"]);
  });

  it("Wave EY: weapon quick-fire slots surface cycling countdowns and disable dry weapons", async () => {
    const f = fixtureFrame();
    f.weapons = [
      { ...f.weapons[0]!, id: "cannon", ready: false, ready_in_ms: 3400, rounds: 6, rounds_max: 12 },
      { ...f.weapons[1]!, id: "machine_gun", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 60 },
    ];
    mount(f);
    await tick();
    const cyclingBtn = screen.getByRole("button", { name: "1:cannon 4s" }) as HTMLButtonElement;
    const dryBtn = screen.getByRole("button", { name: "2:machine_gun Dry" }) as HTMLButtonElement;
    expect(cyclingBtn.getAttribute("data-cycling")).toBe("true");
    expect(cyclingBtn.disabled).toBe(false);
    expect(dryBtn.getAttribute("data-dry")).toBe("true");
    expect(dryBtn.disabled).toBe(true);
  });

  it("supports zoom in all three cameras and click-to-lock in first-person", async () => {
    const { helm, picture, frame } = mount(fixtureFrame());
    await tick();
    // In first-person, zoom floors at 100% and steps up to 200%.
    const zoomOutBtn = screen.getByTitle("Zoom out (-)") as HTMLButtonElement;
    const zoomInBtn = screen.getByTitle("Zoom in (+)") as HTMLButtonElement;
    expect(zoomOutBtn.disabled).toBe(true);
    expect(zoomInBtn.disabled).toBe(false);
    await press(frame, "-");
    expect(screen.getByTitle("Reset zoom").textContent).toBe("100%");
    await press(frame, "+");
    expect(screen.getByTitle("Reset zoom").textContent).toBe("125%");
    expect(zoomOutBtn.disabled).toBe(false);
    // Stepping up to 200% disables Zoom in (+) cleanly
    await press(frame, "+");
    await press(frame, "+");
    await press(frame, "+");
    expect(screen.getByTitle("Reset zoom").textContent).toBe("200%");
    expect(zoomInBtn.disabled).toBe(true);
    await press(frame, "-");
    await press(frame, "-");
    await press(frame, "-");
    expect(screen.getByTitle("Reset zoom").textContent).toBe("125%");
    expect(zoomInBtn.disabled).toBe(false);
    // Each camera keeps its own zoom: the overhead opens at 100% whatever
    // first person was left at, and steps below it.
    picture.kind = "overhead";
    await tick();
    expect(screen.getByTitle("Reset zoom").textContent).toBe("100%");
    await press(frame, "-");
    expect(screen.getByTitle("Reset zoom").textContent).toBe("75%");
    // The 2.5D camera opens zoomed out, and its reset is back to that.
    picture.kind = "iso25d";
    await tick();
    expect(screen.getByTitle("Reset zoom").textContent).toBe("50%");
    await press(frame, "+");
    await fireEvent.click(screen.getByTitle("Reset zoom"));
    expect(screen.getByTitle("Reset zoom").textContent).toBe("50%");
    picture.kind = "cockpit";
    await tick();
    expect(screen.getByTitle("Reset zoom").textContent).toBe("125%");
    expect(picture.zoomByKind).toEqual({ cockpit: 1_250, overhead: 750, iso25d: 500 });

    // Clicking dead ahead on the first-person canvas locks contact BA (bearing 45°, camera 45°).
    const c = document.querySelector("canvas") as HTMLCanvasElement;
    vi.spyOn(c, "getBoundingClientRect").mockReturnValue({
      left: 0,
      top: 0,
      width: 640,
      height: 480,
      right: 640,
      bottom: 480,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    });
    await fireEvent.click(c, { clientX: 320, clientY: 240 });
    expect(helm.mock.calls).toEqual([["LOCK BA"]]);
  });

  it("B-115: a click on a neutral in the picture locks it, and a click on a friendly does not", async () => {
    vi.spyOn(HTMLCanvasElement.prototype, "getBoundingClientRect").mockReturnValue(
      new DOMRect(0, 0, 640, 480),
    );
    for (const [relation, sent] of [
      ["neutral", [["LOCK BA"]]],
      ["friend", []],
    ] as const) {
      const raw = fixtureFrame();
      raw.contacts = raw.contacts.map((c) =>
        c.designator === "BA" ? { ...c, friendly: relation === "friend", relation, reads_dead: false } : c,
      );
      const m = mount(raw);
      await tick();
      await fireEvent.click(document.querySelector("canvas")!, { clientX: 320, clientY: 240 });
      expect(m.helm.mock.calls, relation).toEqual(sent);
      m.unmount();
    }
  });

  it("t walks the fixture's contacts hostiles first, then unidentified, then the rest, wrapping", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    for (let i = 0; i < 4; i++) await press(frame, "t");
    expect(helm.mock.calls).toEqual([["LOCK X3"], ["LOCK X4"], ["LOCK RB"], ["LOCK BA"]]);
  });

  it("T walks back from the frame's lock once the asked lock is stale", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "T", { shiftKey: true });
    expect(helm.mock.calls).toEqual([["LOCK RB"]]);
    // The frame never showed RB: past the window the frame's BA is the lock
    // again.
    vi.advanceTimersByTime(2_000);
    await press(frame, "T", { shiftKey: true });
    expect(helm.mock.calls.at(-1)).toEqual(["LOCK RB"]);
  });

  it("t with no contacts sends nothing", async () => {
    const { helm, frame } = mount(fixtureFrame({ contacts: [] }));
    await tick();
    await press(frame, "t");
    expect(helm).not.toHaveBeenCalled();
  });

  it("F1 prefills ORDER ALL and F2 to F6 the slots, taking the keys from the browser", async () => {
    const { helm, prefill, frame } = mount(fixtureFrame());
    await tick();
    expect(await press(frame, "F1")).toBe(false);
    expect(prefill.mock.calls).toEqual([["ORDER ALL "]]);
    expect(await press(frame, "F5")).toBe(false);
    expect(await press(frame, "F6")).toBe(false);
    expect(prefill.mock.calls.slice(1)).toEqual([["ORDER 5 "], ["ORDER 6 "]]);
    expect(helm).not.toHaveBeenCalled();
  });

  it("uses the projected detachment slot and version for F1 without sending", async () => {
    const cockpit = fixtureFrame({ detachment: {
      id: "7", revision: "8", term: "9", leader_slot: 1,
      slots: [{ slot: 1, callsign: "RA", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:7:8:9 1 " }],
      all_order_prefill: "ORDER DT:7:8:9 ALL ", my_order: null, wilco_command: null, negative_command: null,
    } });
    const { helm, prefill, frame } = mount(cockpit);
    await tick();
    expect(await press(frame, "F1")).toBe(false);
    expect(prefill.mock.calls).toEqual([["ORDER DT:7:8:9 1 "]]);
    expect(await press(frame, "F2")).toBe(false);
    expect(prefill).toHaveBeenCalledTimes(1);
    expect(helm).not.toHaveBeenCalled();
  });

  it("does not fall back to unversioned orders for malformed detachment data", async () => {
    const { helm, prefill, frame } = mount(fixtureFrame({ detachment: { id: "bad" } }));
    await tick();
    expect(await press(frame, "F1")).toBe(false);
    expect(prefill).not.toHaveBeenCalled();
    expect(helm).not.toHaveBeenCalled();
  });

  it("leaves a chord to the browser", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    expect(await press(frame, "w", { ctrlKey: true })).toBe(true);
    expect(await press(frame, "t", { metaKey: true })).toBe(true);
    vi.advanceTimersByTime(SPEED_COALESCE_MS * 2);
    expect(helm).not.toHaveBeenCalled();
  });

  it("a and d turn as the arrows do", async () => {
    const { helm, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "a");
    expect(helm.mock.calls).toEqual([["HEADING 44 QUIET"]]);
    vi.advanceTimersByTime(ORDER_GAP_MS * 2);
    await fireEvent.keyUp(frame, { key: "a" });
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 35 QUIET"]);
    // `d` back from where the picture stands: its tap's degree, then the hold.
    await press(frame, "d");
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 36 QUIET"]);
    vi.advanceTimersByTime(ORDER_GAP_MS * 2);
    await fireEvent.keyUp(frame, { key: "d" });
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 45 QUIET"]);
  });

  it("q and e swing the look as , and . do", async () => {
    const { picture, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "q");
    vi.advanceTimersByTime(LOOK_STEP_MS);
    expect(picture.lookMdeg).toBe(swingLook(0, -1, LOOK_STEP_MS));
    await press(frame, "q");
    await press(frame, "c");
    expect(picture.lookMdeg).toBe(0);
    await press(frame, "e");
    vi.advanceTimersByTime(LOOK_STEP_MS);
    expect(picture.lookMdeg).toBe(swingLook(0, 1, LOOK_STEP_MS));
  });

  it("v cycles across the three cockpit cameras locally (cockpit → overhead → iso25d → cockpit)", async () => {
    const { picture, frame } = mount(fixtureFrame());
    await tick();
    await press(frame, "v");
    await tick();
    expect(picture.kind).toBe("overhead");
    expect(picture.on).toBe(true);
    await press(frame, "v");
    await tick();
    expect(picture.kind).toBe("iso25d");
    await press(frame, "v");
    await tick();
    expect(picture.kind).toBe("cockpit");
  });

  it("lists the keys in the header", async () => {
    mount(fixtureFrame());
    await tick();
    expect(document.querySelector(".legend")?.textContent?.replace(/\s+/g, " ")).toBe(
      "a d turn · w s speed · x stop · q e look · c centre · v view · f free/hold · g volley · t T lock · n scan · " +
        "b glass · z startup · m emcon · l auto-target · F auto-fire · y N answer · F1–F6 order",
    );
  });
});

describe("PictureView mounted, drawn here: a fresh canvas is painted", () => {
  /** Every canvas's 2D context, recording the frames put on it by the
   * picture drawn here (`paints`). */
  let paints: Map<HTMLCanvasElement, number>;
  let getContext: typeof HTMLCanvasElement.prototype.getContext;

  beforeEach(() => {
    paints = new Map();
    getContext = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement) {
      return {
        putImageData: () => {
          paints.set(this, (paints.get(this) ?? 0) + 1);
        },
      };
    } as unknown as typeof HTMLCanvasElement.prototype.getContext;
    // Animation frames as (fake) timers, stamped with the (fake) clock.
    vi.stubGlobal("requestAnimationFrame", (cb: FrameRequestCallback) =>
      setTimeout(() => cb(Date.now()), 16),
    );
    vi.stubGlobal("cancelAnimationFrame", (id: number) => clearTimeout(id));
  });

  afterEach(() => {
    HTMLCanvasElement.prototype.getContext = getContext;
  });

  /** The module's promise settled and the effects it wakes run. */
  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) await Promise.resolve();
    await tick();
  }

  /** A frame's worth of (fake) time, and the effects a paint wakes. */
  async function frameTime(): Promise<void> {
    vi.advanceTimersByTime(LOCAL_FRAME_MS + 16);
    await tick();
  }

  it("paints the first frame, and the same frame again onto the canvas a hide and show makes", async () => {
    const { unmount } = mount();
    await settle();
    const first = document.querySelector("canvas");
    expect(first).not.toBeNull();
    expect(screen.getByText("Waiting for the first picture…")).toBeTruthy();
    await frameTime();
    expect(paints.get(first as HTMLCanvasElement)).toBe(1);
    expect(screen.queryByText("Waiting for the first picture…")).toBeNull();
    // Unchanged: no further paint.
    await frameTime();
    expect(paints.get(first as HTMLCanvasElement)).toBe(1);

    await fireEvent.click(screen.getByRole("button", { name: "Hide the picture" }));
    expect(document.querySelector("canvas")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Show the picture" }));
    const second = document.querySelector("canvas");
    expect(second).not.toBeNull();
    expect(second).not.toBe(first);
    // Nothing is on the new canvas yet: it says so, and the unchanged frame
    // is painted onto it at the next tick all the same.
    expect(screen.getByText("Waiting for the first picture…")).toBeTruthy();
    await frameTime();
    expect(paints.get(second as HTMLCanvasElement)).toBe(1);
    expect(screen.queryByText("Waiting for the first picture…")).toBeNull();
    // Torn down while the stubs stand: its animation frame is cancelled by
    // the stub that made it.
    unmount();
  });

  it("paints the overhead and 2.5D tactical cameras locally on v and first person again on v back", async () => {
    const setKind = vi.spyOn(fake.module, "setKind");
    const { picture, frame, unmount } = mount(fixtureFrame());
    await settle();
    await frameTime();
    const c = document.querySelector("canvas") as HTMLCanvasElement;
    expect(paints.get(c)).toBe(1);
    expect(setKind).toHaveBeenLastCalledWith(KIND_COCKPIT);

    await fireEvent.keyDown(frame, { key: "v" });
    await settle();
    await frameTime();
    expect(picture.kind).toBe("overhead");
    expect(picture.on).toBe(true);
    expect(setKind).toHaveBeenLastCalledWith(KIND_OVERHEAD);
    expect(paints.get(c)).toBe(2);

    // Unchanged overhead: no extra paint.
    await frameTime();
    expect(paints.get(c)).toBe(2);

    // Step to 2.5D tactical camera.
    await fireEvent.keyDown(frame, { key: "v" });
    await settle();
    await frameTime();
    expect(picture.kind).toBe("iso25d");
    expect(setKind).toHaveBeenLastCalledWith(KIND_ISO25D);
    expect(paints.get(c)).toBe(3);

    // Back to first person: painted here again.
    await fireEvent.keyDown(frame, { key: "v" });
    await settle();
    await frameTime();
    expect(picture.kind).toBe("cockpit");
    expect(setKind).toHaveBeenLastCalledWith(KIND_COCKPIT);
    expect(paints.get(c)).toBe(4);
    unmount();
  });

  it("handles cockpit flight keys on document.body without requiring .frame focus, while ignoring text inputs", async () => {
    const { helm, prefill, unmount } = mount(fixtureFrame({ max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    // Key pressed on document.body (not .frame) still works and calls preventDefault.
    expect(await fireEvent.keyDown(document.body, { key: "w" })).toBe(false);
    expect(helm.mock.calls).toEqual([["SPEED 6 QUIET"]]);

    // Typing inside an input/textarea is left to the text field (except F1–F6).
    const input = document.createElement("textarea");
    document.body.appendChild(input);
    expect(await fireEvent.keyDown(input, { key: "w" })).toBe(true);
    expect(await fireEvent.keyDown(input, { key: "F2" })).toBe(false);
    expect(prefill.mock.calls).toEqual([["ORDER 2 "]]);
    document.body.removeChild(input);
    unmount();
  });

  it("predicts hull rotation smoothly during a held turn and orders the predicted heading on release", async () => {
    const renderSpy = vi.spyOn(fake.module, "render");
    const { helm, frame, unmount } = mount(fixtureFrame({ heading_deg: 45, power: "online" }));
    await settle();
    await frameTime();
    await fireEvent.keyDown(frame, { key: "d" });
    expect(helm.mock.calls).toEqual([["HEADING 46 QUIET"]]);

    // The swing is a degree in its first 200 ms, then 30°/s: the 16 ms rAF tick at 462 ms
    // rendered +8_860 mdeg of hull offset, with the hold's order of 250 ms (55°) on the tape,
    // and releasing at 500 ms orders the heading the picture shows (45° + 10°).
    vi.advanceTimersByTime(500);
    await tick();
    // The picture opens at 1280x720 unless this browser was told otherwise.
    expect(renderSpy).toHaveBeenLastCalledWith(
      1280,
      720,
      expect.objectContaining({
        offsetMdeg: 8_860,
        hullOffsetMdeg: 8_860,
        orderedMdeg: 55_000,
      }),
    );

    // Releasing the key orders the shown 55° heading, not the stale 45° keyframe heading.
    await fireEvent.keyUp(frame, { key: "d" });
    expect(helm.mock.calls.at(-1)).toEqual(["HEADING 55 QUIET"]);

    // Clicking the HD resolution toggle switches rendering to 640×480, and the
    // choice is kept for the next visit.
    const hdBtn = screen.getByLabelText("HD resolution toggle");
    expect(hdBtn.textContent).toBe("1280p");
    await fireEvent.click(hdBtn);
    expect(hdBtn.textContent).toBe("640p");
    expect(localStorage.getItem("rustmush.pictureHd")).toBe("off");
    await frameTime();
    expect(renderSpy).toHaveBeenLastCalledWith(
      640,
      480,
      expect.any(Object),
    );
    unmount();
    mount(fixtureFrame());
    await tick();
    expect(screen.getByLabelText("HD resolution toggle").textContent).toBe("640p");
  });

  it("switches camera modes via header pills and orders HEADING on HUD compass tape click", async () => {
    const { picture, helm, unmount } = mount(fixtureFrame({ heading_deg: 90, power: "online" }));
    await settle();
    await frameTime();

    await fireEvent.click(screen.getByRole("button", { name: "Overhead" }));
    expect(picture.kind).toBe("overhead");
    await fireEvent.click(screen.getByRole("button", { name: "2.5D" }));
    expect(picture.kind).toBe("iso25d");
    await fireEvent.click(screen.getByRole("button", { name: "1st" }));
    expect(picture.kind).toBe("cockpit");

    const canvas = document.querySelector("canvas") as HTMLCanvasElement;
    canvas.getBoundingClientRect = () =>
      ({
        left: 0,
        top: 0,
        width: 1000,
        height: 500,
      }) as DOMRect;
    // normX = 0.65 (halfway right on the 0.20..0.80 tape => +15° from HEADING=45° = 60°), normY = 0.05
    await fireEvent.click(canvas, { clientX: 650, clientY: 25 });
    expect(helm).toHaveBeenLastCalledWith("HEADING 60 QUIET");
    unmount();
  });

  it("renders the cockpit glass overlay in 1st-person view, toggles it via the Glass button, and shows ballistic cracks when damaged", async () => {
    localStorage.removeItem("rustmush.cockpit_glass");
    const damagedFrame = fixtureFrame();
    const { unmount } = mount(damagedFrame);
    await settle();
    await frameTime();

    const overlay = screen.getByLabelText("cockpit glass overlay");
    expect(overlay).toBeTruthy();
    // Fixture frame has destroyed right_track, so glassDamageLevel is 2.
    expect(overlay.getAttribute("data-damage")).toBe("2");
    expect(overlay.querySelector(".glass-cracks")).not.toBeNull();
    expect(overlay.querySelector(".glass-cracks-heavy")).not.toBeNull();

    const glassBtn = screen.getByRole("button", { name: "cockpit glass" });
    await fireEvent.click(glassBtn);
    expect(screen.queryByLabelText("cockpit glass overlay")).toBeNull();
    expect(localStorage.getItem("rustmush.cockpit_glass")).toBe("off");

    await fireEvent.click(glassBtn);
    expect(screen.getByLabelText("cockpit glass overlay")).toBeTruthy();
    expect(localStorage.getItem("rustmush.cockpit_glass")).toBe("on");
    localStorage.removeItem("rustmush.cockpit_glass");
    unmount();
  });

  it("renders space camera views (Holo-Tank, Space Canopy, 6-DOF Dock) and dispatches 6-DOF docking orders (SF.18)", async () => {
    const setKind = vi.spyOn(fake.module, "setKind");
    const { picture, helm, frame, unmount } = mount(fixtureFrame());
    await settle();
    picture.observeSpaceHolotank({ ship_id: "ship.1", contacts: [] });
    await tick();
    await frameTime();

    expect(picture.spaceMode).toBe("holotank");
    expect(setKind).toHaveBeenLastCalledWith(KIND_HOLOTANK);

    // Cycle space views with `v`: holotank -> space_cockpit, and back while nothing docks (B-346).
    await fireEvent.keyDown(frame, { key: "v" });
    await tick();
    await frameTime();
    expect(picture.spaceMode).toBe("space_cockpit");
    expect(setKind).toHaveBeenLastCalledWith(KIND_SPACE_COCKPIT);
    const dockCamera = screen.getByRole("button", { name: "6-DOF Dock" }) as HTMLButtonElement;
    expect(dockCamera.disabled).toBe(true);
    expect(dockCamera.title).toBe("No docking under way");
    await fireEvent.keyDown(frame, { key: "v" });
    expect(picture.spaceMode).toBe("holotank");

    // A docking frame turns the picture to its camera, and `v` then comes round to it again.
    picture.observeSpaceCockpit(withOrders({ seated: true, hull_pct: 90 }));
    picture.spaceCockpitData ??= withOrders({ seated: true });
    picture.observeSpaceDocking({
      active: true,
      session_id: "dock.sf18.1",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 1800, vz_mmps: 100 },
    });
    await tick();
    expect(dockCamera.disabled).toBe(false);
    for (const camera of ["holotank", "space_cockpit", "docking"]) {
      await fireEvent.keyDown(frame, { key: "v" });
      expect(picture.spaceMode).toBe(camera);
    }
    await tick();
    await frameTime();
    expect(setKind).toHaveBeenLastCalledWith(KIND_DOCKING);

    // Non-colliding 6-DOF docking keyboard orders and toolbar buttons (`D-35-16`).
    await fireEvent.keyDown(frame, { key: "w" });
    await fireEvent.keyDown(frame, { key: "ArrowUp" });
    await fireEvent.keyDown(frame, { key: "q" });
    await fireEvent.keyDown(frame, { key: "r" });
    await fireEvent.keyDown(frame, { key: "x" });
    expect(helm.mock.calls).toEqual([
      ["+helm/dock DOCK TRANS UP"],
      ["+helm/dock DOCK PITCH UP"],
      ["+helm/dock DOCK ROLL CCW"],
      ["+helm/dock DOCK CLOSURE FORWARD"],
      ["+helm/dock DOCK DAMPENERS TOGGLE"],
    ]);

    const dampBtn = screen.getByRole("button", { name: "Dampeners (X)" });
    await fireEvent.click(dampBtn);
    expect(helm).toHaveBeenLastCalledWith("+helm/dock DOCK DAMPENERS TOGGLE");

    // Wave CQ: 1-click Abort Dock button in 6-DOF docking toolbar
    await fireEvent.click(screen.getByLabelText("abort 6-DOF docking"));
    expect(helm).toHaveBeenLastCalledWith("+helm/dock abort");

    await fireEvent.click(screen.getByRole("button", { name: "Holo-Tank" }));
    expect(picture.spaceMode).toBe("holotank");

    // Wave AF + Review B-04: Space combat PDC hotkeys (`p` -> manual, `P` -> auto) and 6-DOF Docking 5-Gate telemetry HUD
    helm.mockClear();
    await fireEvent.keyDown(frame, { key: "p" });
    await fireEvent.keyDown(frame, { key: "P" });
    expect(helm.mock.calls).toEqual([["+tac/pdc manual"], ["+tac/pdc auto"]]);

    picture.spaceCockpitData ??= withOrders({ seated: true });

    picture.observeSpaceDocking({
      active: true,
      session_id: "dock.7.1",
      target_label: "Ceres Cradle 02",
      dx_mm: 80,
      dy_mm: -40,
      dz_mm: 400,
      vx_mmps: 0,
      vy_mmps: 0,
      vz_mmps: 950,
      pitch_mdeg: 500,
      yaw_mdeg: -400,
      roll_mdeg: 1000,
      dampeners: true,
    });
    await tick();
    const dockHud = screen.getByLabelText("6-DOF docking alignment telemetry");
    expect(dockHud.textContent).toContain("4/5");
    expect(dockHud.textContent).toContain("Z 400mm");
    expect(dockHud.textContent).toContain("Clos 950mm/s");
    expect(dockHud.textContent).toContain("Over-speed! Brake (F)");
    // Wave ER: 6-DOF Docking toolbar highlights active Dampeners and over-speed Closure Brake
    const dampToolbarBtn = screen.getByRole("button", { name: "Dampeners (X)" });
    const brakeToolbarBtn = screen.getByRole("button", { name: "Closure − (F)" });
    const fwdClosureBtn = screen.getByRole("button", { name: "Closure + (R)" }) as HTMLButtonElement;
    expect(dampToolbarBtn.classList.contains("active")).toBe(true);
    expect(dampToolbarBtn.getAttribute("aria-pressed")).toBe("true");
    expect(brakeToolbarBtn.classList.contains("danger")).toBe(true);
    // Wave FI: over-speed disables Closure + (R), and 5/5 all-green surfaces Capture Ready
    expect(fwdClosureBtn.disabled).toBe(true);

    picture.spaceCockpitData ??= withOrders({ seated: true });

    picture.observeSpaceDocking({
      active: true,
      session_id: "dock.7.1",
      target_label: "Ceres Cradle 02",
      dx_mm: 20,
      dy_mm: -10,
      dz_mm: 300,
      vx_mmps: 0,
      vy_mmps: 0,
      vz_mmps: 240,
      pitch_mdeg: 200,
      yaw_mdeg: -150,
      roll_mdeg: 300,
      dampeners: true,
    });
    await tick();
    expect(fwdClosureBtn.disabled).toBe(false);
    const capturePill = screen.getByLabelText("docking capture ready");
    expect(capturePill.getAttribute("data-capture-ready")).toBe("true");
    expect(capturePill.textContent).toContain("5/5 Capture Ready");
    unmount();
  });

  it("Wave FY: blocks combat/helm keyboard shortcuts when wrecked and blocks dry weapon fire/volley keys", async () => {
    const wrecked = mount(fixtureFrame({ wreck: true, ecm: "on" }));
    await tick();
    for (const [key, init] of [
      ["f", {}],
      ["g", {}],
      ["t", {}],
      ["n", {}],
      ["z", {}],
      ["m", {}],
      ["l", {}],
      ["F", { shiftKey: true }],
      ["!", { shiftKey: true }],
    ] as const) {
      await fireEvent.keyDown(wrecked.frame, { key, ...init });
    }
    expect(wrecked.helm).not.toHaveBeenCalled();
    wrecked.unmount();

    const dryFrame = fixtureFrame();
    dryFrame.weapons = [
      { ...dryFrame.weapons[0]!, id: "cannon", ready: false, rounds: 0, rounds_max: 12 },
      { ...dryFrame.weapons[1]!, id: "machine_gun", ready: false, rounds: 0, rounds_max: 60 },
    ];
    const dry = mount(dryFrame);
    await tick();
    await fireEvent.keyDown(dry.frame, { key: "g" });
    await fireEvent.keyDown(dry.frame, { key: "!", shiftKey: true });
    await fireEvent.keyDown(dry.frame, { key: "@", shiftKey: true });
    expect(dry.helm).not.toHaveBeenCalled();
    dry.unmount();
  });

  it("Wave FZ: blocks wrecked/immobile helm keys and canvas clicks, and blocks over-speed docking closure key r", async () => {
    const wrecked = mount(fixtureFrame({ wreck: true, max_speed_kph: 60, reverse_kph: 20 }));
    await settle();
    await frameTime();
    await fireEvent.keyDown(wrecked.frame, { key: "w" });
    await fireEvent.keyDown(wrecked.frame, { key: "s" });
    await fireEvent.keyDown(wrecked.frame, { key: "a" });
    await fireEvent.keyDown(wrecked.frame, { key: "x" });
    const c = document.querySelector("canvas") as HTMLCanvasElement;
    c.getBoundingClientRect = () =>
      ({ left: 0, top: 0, width: 1000, height: 500 }) as DOMRect;
    await fireEvent.click(c, { clientX: 650, clientY: 25 });
    await fireEvent.click(c, { clientX: 500, clientY: 250 });
    wrecked.picture.kind = "overhead";
    await tick();
    await fireEvent.dblClick(c, { clientX: 700, clientY: 200 });
    expect(wrecked.helm).not.toHaveBeenCalled();
    wrecked.unmount();

    const immobile = mount(fixtureFrame({ immobile: true, max_speed_kph: 60, reverse_kph: 20 }));
    await tick();
    await fireEvent.keyDown(immobile.frame, { key: "w" });
    await fireEvent.keyDown(immobile.frame, { key: "s" });
    await fireEvent.keyDown(immobile.frame, { key: "x" });
    expect(immobile.helm).not.toHaveBeenCalled();
    immobile.unmount();

    const dock = mount(fixtureFrame());
    await settle();
    dock.picture.spaceCockpitData ??= withOrders({ seated: true });
    dock.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.fz.1",
      target_label: "Ceres Cradle 02",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 400,
      vx_mmps: 0,
      vy_mmps: 0,
      vz_mmps: 950,
      pitch_mdeg: 0,
      yaw_mdeg: 0,
      roll_mdeg: 0,
      dampeners: true,
    });
    await tick();
    dock.helm.mockClear();
    await fireEvent.keyDown(dock.frame, { key: "r" });
    expect(dock.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(dock.frame, { key: "f" });
    expect(dock.helm).toHaveBeenLastCalledWith("+helm/dock DOCK CLOSURE REVERSE");
    dock.unmount();
  });

  it("Wave GK: guards Space z/x/c hotkeys against blocked/dry mounts, blocks F1-F6 when wrecked, and exposes Space viewport aria-labels", async () => {
    // 1. Wrecked hull blocks F1-F6 detachment order prefills
    const wrk = mount(fixtureFrame({ wreck: true }));
    await tick();
    await fireEvent.keyDown(wrk.frame, { key: "F1" });
    await fireEvent.keyDown(wrk.frame, { key: "F2" });
    expect(wrk.prefill).not.toHaveBeenCalled();
    wrk.unmount();

    // 2. Space holotank/cockpit modes expose Space viewport aria-label and guard z/x/c against blocked lasers & dry railgun/torps
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceHolotank({
      range_km: 100,
      contacts: [{ id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 }],
    });
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      fire: {
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
          { id: "rail_1", family: "spinal", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 4 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceMode = "holotank";
    await tick();
    expect(sp.frame.getAttribute("aria-label")).toContain("3D space holo-tank view");

    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();

    // Scan (r) and PDC (p) still fire cleanly when weapons are blocked/dry
    await fireEvent.keyDown(sp.frame, { key: "r" });
    expect(sp.helm).toHaveBeenLastCalledWith("+tac/scan");

    // Restoring offensive laser + loaded spinal & torpedo magazines re-enables z/x/c
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      fire: {
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 2, rounds_max: 4 },
        ],
      },
    }));
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm.mock.calls.map((c) => c[0])).toEqual(["+tac/beam", "+tac/torp", "+tac/railgun"]);

    sp.picture.spaceMode = "space_cockpit";
    await tick();
    expect(sp.frame.getAttribute("aria-label")).toContain("space bridge canopy view");

    sp.picture.spaceMode = "docking";
    await tick();
    expect(sp.frame.getAttribute("aria-label")).toContain("6-DOF docking view");
    sp.unmount();
  });

  it("Wave GL: Backspace aborts active 6-DOF docking cleanly", async () => {
    const dock = mount(fixtureFrame());
    await settle();
    dock.picture.spaceCockpitData ??= withOrders({ seated: true });
    dock.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.gl.1",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 1800, vz_mmps: 250 },
    });
    dock.picture.spaceMode = "docking";
    await tick();
    dock.helm.mockClear();
    await fireEvent.keyDown(dock.frame, { key: "Backspace" });
    expect(dock.helm).toHaveBeenCalledWith("+helm/dock abort");
    dock.unmount();
  });

  it("Wave GS: g volley hotkey blocks while all weapons are cycling and emits FIRE ALL once a weapon is ready", async () => {
    const f = fixtureFrame();
    f.weapons = f.weapons.map((w) => ({ ...w, ready: false, ready_in_ms: 2500 }));
    const mounted = mount(f);
    await tick();
    mounted.helm.mockClear();
    await fireEvent.keyDown(mounted.frame, { key: "g" });
    expect(mounted.helm).not.toHaveBeenCalled();
    mounted.unmount();

    const readyFrame = fixtureFrame();
    const mountedReady = mount(readyFrame);
    await tick();
    mountedReady.helm.mockClear();
    await fireEvent.keyDown(mountedReady.frame, { key: "g" });
    expect(mountedReady.helm).toHaveBeenCalledWith("FIRE ALL");
    mountedReady.unmount();
  });

  it("Wave GT: Space z/x/c hotkeys block past_reach, too_hot, and down mounts cleanly", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 90,
      heat_permille: 400,
      delta_v_mps: 200,
      fire: {
        lock_id: "raider_gt",
        mounts: [
          { id: "laser_1", family: "laser", state: "past_reach", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "down", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceMode = "holotank";
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();

    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 200,
      fire: {
        lock_id: "raider_gt",
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    }));
    await tick();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm.mock.calls.map((c) => c[0])).toEqual(["+tac/beam", "+tac/torp", "+tac/railgun"]);
    sp.unmount();
  });

  it("Wave HA: PictureView weapon quick-fire slots and g / Shift+1 hotkeys block when locked target is wrecked", async () => {
    const raw = fixtureFrame();
    raw.lock_designator = "BA";
    raw.contacts = raw.contacts.map((c) => (c.designator === "BA" ? { ...c, reads_dead: true } : c));
    const mounted = mount(raw);
    await tick();

    const slot1 = screen.getByRole("button", { name: /^1:cannon/i }) as HTMLButtonElement;
    expect(slot1.disabled).toBe(true);
    expect(slot1.title).toBe("Locked target is wrecked");

    mounted.helm.mockClear();
    await fireEvent.keyDown(mounted.frame, { key: "g" });
    await fireEvent.keyDown(mounted.frame, { key: "!", shiftKey: true, code: "Digit1" });
    expect(mounted.helm).not.toHaveBeenCalled();

    mounted.unmount();
  });

  it("Wave HF: 6-DOF Docking HUD escalates Over-speed pill with Collar Scrape within 1200mm", async () => {
    const mounted = mount(fixtureFrame());
    await settle();
    mounted.picture.spaceCockpitData ??= withOrders({ seated: true });
    mounted.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.hf.1",
      target_label: "Ceres Cradle 02",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 2400,
      vx_mmps: 0,
      vy_mmps: 0,
      vz_mmps: 950,
      pitch_mdeg: 0,
      yaw_mdeg: 0,
      roll_mdeg: 0,
      dampeners: true,
    });
    await tick();
    const hudFar = screen.getByLabelText("6-DOF docking alignment telemetry");
    expect(hudFar.textContent).toContain("Over-speed! Brake (F)");
    expect(hudFar.textContent).not.toContain("Collar Scrape");
    expect(hudFar.querySelector("[data-scrape-danger='true']")).toBeNull();

    mounted.picture.spaceCockpitData ??= withOrders({ seated: true });

    mounted.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.hf.1",
      target_label: "Ceres Cradle 02",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 900,
      vx_mmps: 0,
      vy_mmps: 0,
      vz_mmps: 950,
      pitch_mdeg: 0,
      yaw_mdeg: 0,
      roll_mdeg: 0,
      dampeners: true,
    });
    await tick();
    const hudNear = screen.getByLabelText("6-DOF docking alignment telemetry");
    expect(hudNear.textContent).toContain("Over-speed! Brake (F) · Collar Scrape");
    expect(hudNear.querySelector("[data-scrape-danger='true']")).not.toBeNull();

    mounted.unmount();
  });

  it("Wave HM: blocks scan hotkey n, target cover pill, and dry unarmed auto-fire F on locked wreck / empty ammo", async () => {
    const raw = fixtureFrame({ rules: [] });
    raw.lock_designator = "BA";
    raw.contacts = raw.contacts.map((c) => (c.designator === "BA" ? { ...c, reads_dead: true } : c));
    raw.weapons = raw.weapons.map((w) => ({ ...w, rounds: 0, rounds_max: 20, ready: false }));
    const mounted = mount(raw, { targetTerrainCover: "Woods" });
    await tick();

    // Locked wreck suppresses Tgt Woods pill and blocks n scan hotkey
    expect(screen.queryByLabelText("visor target terrain cover")).toBeNull();
    mounted.helm.mockClear();
    await fireEvent.keyDown(mounted.frame, { key: "n" });
    expect(mounted.helm).not.toHaveBeenCalled();

    // All-dry unarmed battery disables header auto-fire toggle button and blocks F hotkey
    const wfBtn = document.querySelector("button.wf-btn") as HTMLButtonElement;
    expect(wfBtn.disabled).toBe(true);
    expect(wfBtn.title).toBe("All weapons out of ammo");
    await fireEvent.keyDown(mounted.frame, { key: "F", shiftKey: true });
    expect(mounted.helm).not.toHaveBeenCalled();

    mounted.unmount();
  });

  it("Wave HS: Space z/x/c weapon hotkeys block on friendly or derelict locks while preserving scan and PDC", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceHolotank({
      range_km: 100,
      lock: "ally_hs",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "ally_hs", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "hulk_hs", label: "Drifter", kind: "derelict", relation: "hostile", x_km: 14, y_km: 0, z_km: 0 },
        { id: "raider_hs", label: "Corsair", kind: "ship", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 },
      ],
    });
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      fire: {
        lock_id: "ally_hs",
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceMode = "holotank";
    await tick();

    // 1. Locked friendly blocks z/x/c while allowing r (scan) and p (PDC)
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(sp.frame, { key: "r" });
    expect(sp.helm).toHaveBeenLastCalledWith("+tac/scan");

    // 2. Locked derelict also blocks z/x/c
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      fire: {
        lock_id: "hulk_hs",
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();

    // 3. Switching lock to hostile restores z/x/c firing cleanly
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      fire: {
        lock_id: "raider_hs",
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    }));
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm.mock.calls.map((c) => c[0])).toEqual(["+tac/beam", "+tac/torp", "+tac/railgun"]);
    sp.unmount();
  });

  it("Wave HW: Ground PictureView disables quick-fire slots and blocks g / Shift+1 hotkeys on locked friendly (relation:'own')", async () => {
    const raw = fixtureFrame();
    raw.lock_designator = "R2";
    raw.contacts = [
      {
        ...raw.contacts[0]!,
        designator: "R2",
        friendly: false,
        relation: "own",
        party: "R",
        reads_dead: false,
      },
      ...raw.contacts,
    ];
    const mounted = mount(raw);
    await tick();

    const wpnBtns = [...document.querySelectorAll("button.wpn-slot-btn")] as HTMLButtonElement[];
    expect(wpnBtns.length).toBeGreaterThan(0);
    for (const btn of wpnBtns) {
      expect(btn.disabled).toBe(true);
      expect(btn.title).toContain("Friendly target locked");
    }

    mounted.helm.mockClear();
    await fireEvent.keyDown(mounted.frame, { key: "g" });
    await fireEvent.keyDown(mounted.frame, { key: "!", shiftKey: true });
    expect(mounted.helm).not.toHaveBeenCalled();

    // Scan lock (`n`) remains usable on live friendly
    await fireEvent.keyDown(mounted.frame, { key: "n" });
    expect(mounted.helm).toHaveBeenCalledWith("SCAN R2");
    mounted.unmount();
  });

  it("Wave HX: canopy glass LEDs tint LCK cyan on friendly and slate on wreck, and treat power:'offline' as cold", async () => {
    const raw = fixtureFrame();
    raw.power = "offline" as unknown as typeof raw.power;
    raw.lock_designator = "R2";
    raw.contacts = [
      {
        ...raw.contacts[0]!,
        designator: "R2",
        friendly: false,
        relation: "own",
        party: "R",
        reads_dead: false,
      },
      {
        ...raw.contacts[0]!,
        designator: "W9",
        friendly: false,
        relation: "hostile",
        party: "B",
        reads_dead: true,
      },
    ];
    const mounted = mount(raw);
    await tick();

    const pwrLed = document.querySelector("circle[data-power-cold]");
    expect(pwrLed?.getAttribute("data-power-cold")).toBe("true");
    expect(pwrLed?.getAttribute("fill")).toBe("#d97724");

    const lckLedFriendly = document.querySelector("circle[data-lock-state]");
    expect(lckLedFriendly?.getAttribute("data-lock-state")).toBe("friendly");
    expect(lckLedFriendly?.getAttribute("fill")).toBe("#49b6ff");
    mounted.unmount();

    const wreckRaw = fixtureFrame();
    wreckRaw.lock_designator = "W9";
    wreckRaw.contacts = [
      {
        ...wreckRaw.contacts[0]!,
        designator: "W9",
        friendly: false,
        relation: "hostile",
        party: "B",
        reads_dead: true,
      },
    ];
    const mountedWreck = mount(wreckRaw);
    await tick();
    const lckLedWreck = document.querySelector("circle[data-lock-state]");
    expect(lckLedWreck?.getAttribute("data-lock-state")).toBe("wreck");
    expect(lckLedWreck?.getAttribute("fill")).toBe("#7f8a99");
    mountedWreck.unmount();
  });

  it("Wave HY: 6-DOF docking HUD displays target collar label, the server's countdown (B-118), and live dampener tooltip", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.spaceCockpitData ??= withOrders({ seated: true });
    sp.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.hy.web",
      target_label: "Ceres Bay 4",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 900,
      vz_mmps: 450,
      dampeners_on: false,
      max_frames: 3600,
      seconds_left: 42,
    });
    await tick();

    expect(screen.getByLabelText("docking target collar").textContent).toBe("Ceres Bay 4");
    // The page was opened partway through the approach.
    const remainEl = screen.getByLabelText("docking time remaining");
    expect(remainEl.textContent).toBe("42s left");
    expect(remainEl.classList.contains("danger")).toBe(false);
    await vi.advanceTimersByTimeAsync(12_000);
    expect(remainEl.textContent).toBe("30s left");
    // Each frame brings the server's own figure.
    sp.picture.spaceCockpitData ??= withOrders({ seated: true });
    sp.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.hy.web",
      target_label: "Ceres Bay 4",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 700,
      vz_mmps: 450,
      dampeners_on: false,
      max_frames: 3600,
      seconds_left: 28,
    });
    await vi.advanceTimersByTimeAsync(18_000);
    expect(remainEl.textContent).toBe("10s left");
    expect(remainEl.classList.contains("danger")).toBe(true);
    await vi.advanceTimersByTimeAsync(15_000);
    expect(remainEl.textContent).toBe("0s left");
    const dampBtn = screen.getByRole("button", { name: "Dampeners (X)" }) as HTMLButtonElement;
    expect(dampBtn.getAttribute("aria-pressed")).toBe("false");
    expect(dampBtn.title).toContain("Dampeners free");
    sp.unmount();
  });

  it("B-118: the docking countdown goes on while the view is closed", async () => {
    const first = mount(fixtureFrame());
    await settle();
    first.picture.spaceCockpitData ??= withOrders({ seated: true });
    first.picture.observeSpaceDocking({ active: true, session_id: "dock.b118", dz_mm: 900, seconds_left: 60 });
    await tick();
    expect(screen.getByLabelText("docking time remaining").textContent).toBe("60s left");
    first.unmount();
    await vi.advanceTimersByTimeAsync(25_000);
    const again = mount(fixtureFrame(), {}, first.picture);
    await settle();
    expect(screen.getByLabelText("docking time remaining").textContent).toBe("35s left");
    again.unmount();
  });

  it("Wave IC: PictureView enforces Compact odds floor and blocks weapon slots & motion hotkeys when power is offline or starting", async () => {
    const floorRaw = fixtureFrame({
      power: "online",
      odds_floor_permille: 700,
      rules: [],
    });
    const mFloor = mount(floorRaw);
    await tick();

    const slider = screen.getByLabelText("picture auto-fire odds") as HTMLInputElement;
    expect(Number(slider.min)).toBe(70);
    expect(document.querySelector(".wf-odds")?.textContent).toBe(">=70%");

    const wfBtn = document.querySelector("button.wf-btn") as HTMLButtonElement;
    await fireEvent.click(wfBtn);
    expect(mFloor.helm).toHaveBeenLastCalledWith("FIRE ALL WHEN odds >= 70 AND target = best_hostile");
    mFloor.unmount();

    const coldRaw = fixtureFrame({
      power: "off",
      immobile: false,
    });
    const mCold = mount(coldRaw);
    await tick();

    const coldBtns = [...document.querySelectorAll("button.wpn-slot-btn")] as HTMLButtonElement[];
    expect(coldBtns.length).toBeGreaterThan(0);
    for (const b of coldBtns) {
      expect(b.disabled).toBe(true);
      expect(b.title).toContain("Reactor offline");
    }
    mCold.helm.mockClear();
    await fireEvent.keyDown(mCold.frame, { key: "g" });
    await fireEvent.keyDown(mCold.frame, { key: "!", shiftKey: true });
    await fireEvent.keyDown(mCold.frame, { key: "w" });
    await fireEvent.keyDown(mCold.frame, { key: "x" });
    expect(mCold.helm).not.toHaveBeenCalled();
    mCold.unmount();

    const bootRaw = fixtureFrame({
      power: "starting",
      immobile: false,
    });
    const mBoot = mount(bootRaw);
    await tick();
    const bootBtn = document.querySelector("button.wpn-slot-btn") as HTMLButtonElement;
    expect(bootBtn.disabled).toBe(true);
    expect(bootBtn.title).toContain("Reactor starting");
    mBoot.unmount();
  });

  it("Wave IR: Gunner visor displays reactor cold/starting status, blocks redundant wilco/negative hotkeys, and disables dry auto-fire select/slider", async () => {
    const coldRaw = fixtureFrame({
      power: "off",
      wreck: false,
      rules: [],
      weapons: [{ id: "cannon", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 12, heat: 10, range_m: 400, armed: null }],
      detachment: {
        id: "9",
        revision: "1",
        term: "2",
        leader_slot: 1,
        slots: [{ slot: 1, callsign: "RA", pilot: "Aster", controller: "player", order_prefill: "ORDER DT:9:1:2 1 " }],
        all_order_prefill: "ORDER DT:9:1:2 ALL ",
        my_order: { sequence: "4", from: "Aster", objective: "hold", response: "wilco" },
        wilco_command: "WILCO DT:9:1 4",
        negative_command: "NEGATIVE DT:9:1 4",
      },
    });
    const m = mount(coldRaw);
    await tick();

    // 1. Gunner visor shows Reactor Cold [z] badge
    expect(screen.getByLabelText("visor reactor power status").textContent).toBe("Reactor Cold [z]");

    // 2. Dry unarmed auto-fire disables weapon select and odds slider and ignores change events
    const sel = screen.getByLabelText("picture auto-fire weapon") as HTMLSelectElement;
    const slider = screen.getByLabelText("picture auto-fire odds") as HTMLInputElement;
    expect(sel.disabled).toBe(true);
    expect(slider.disabled).toBe(true);

    // 3. Already-wilco detachment order blocks redundant `y` hotkey while still allowing `N` change
    m.helm.mockClear();
    await fireEvent.keyDown(m.frame, { key: "y" });
    expect(m.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(m.frame, { key: "N", shiftKey: true });
    expect(m.helm).toHaveBeenCalledWith("NEGATIVE DT:9:1 4");
    m.unmount();

    // 4. Reactor starting displays Reactor Starting in visor vitals
    const bootRaw = fixtureFrame({ power: "starting", wreck: false });
    const mBoot = mount(bootRaw);
    await tick();
    expect(screen.getByLabelText("visor reactor power status").textContent).toBe("Reactor Starting");
    mBoot.unmount();
  });

  it("Wave IW: PictureView space hotkeys honor cockpitContacts derelict/friendly fallback without holotank and block keys when .tac-backdrop is open", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.spaceHolotankData = null;
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      contacts: [
        { id: "hulk_iw", label: "Drifter", kind: "ship", relation: "hostile", disabled: true, locked: true },
      ],
      fire: {
        lock_id: "hulk_iw",
        lock: { id: "hulk_iw", label: "Drifter", range_m: 9000, facet: "front" },
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 6 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceMode = "space_cockpit";
    await tick();

    // Without holotank data, cockpitContacts disabled derelict still blocks offensive z/x/c while allowing r scan
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();

    await fireEvent.keyDown(sp.frame, { key: "r" });
    expect(sp.helm).toHaveBeenLastCalledWith("+tac/scan");

    // Open .tac-backdrop overlay blocks window keydown dispatch cleanly
    const backdrop = document.createElement("div");
    backdrop.className = "tac-backdrop";
    document.body.appendChild(backdrop);
    try {
      sp.helm.mockClear();
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "r", cancelable: true }));
      expect(sp.helm).not.toHaveBeenCalled();
    } finally {
      backdrop.remove();
    }

    // So does a native dialog, such as the sealed mind card
    const native = document.createElement("dialog");
    native.open = true;
    document.body.appendChild(native);
    try {
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "r", cancelable: true }));
      expect(sp.helm).not.toHaveBeenCalled();
    } finally {
      native.remove();
    }
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "r", cancelable: true }));
    expect(sp.helm).toHaveBeenLastCalledWith("+tac/scan");

    sp.unmount();
  });

  it("Wave JA + B-115: Ground PictureView asks its screen before a shot at a locked neutral, and tints canopy LCK neutral", async () => {
    const raw = fixtureFrame();
    raw.lock_designator = "N1";
    raw.contacts = [
      {
        ...raw.contacts[0]!,
        designator: "N1",
        friendly: false,
        relation: "neutral",
        party: "N",
        reads_dead: false,
      },
      ...raw.contacts,
    ];
    const mayFire = vi.fn(() => false);
    const mounted = mount(raw, { mayFire });
    await tick();

    // Quick-fire slots stay up, and their tooltip names the relation
    const wpnBtns = [...document.querySelectorAll("button.wpn-slot-btn")] as HTMLButtonElement[];
    expect(wpnBtns.length).toBeGreaterThan(0);
    for (const btn of wpnBtns) {
      expect(btn.disabled).toBe(false);
      expect(btn.title).toContain("Neutral target locked");
    }

    // Canopy glass LCK LED must report neutral state (not crimson hostile)
    const lckLed = document.querySelector("circle[data-lock-state]");
    expect(lckLed?.getAttribute("data-lock-state")).toBe("neutral");
    expect(lckLed?.getAttribute("fill")).toBe("#94b8d0");

    // The slot, volley (`g`) and quick-fire (`Shift+1` / `!`) each ask, and go on its word
    mounted.helm.mockClear();
    const shoot = async (): Promise<void> => {
      await fireEvent.click(wpnBtns[0]!);
      await fireEvent.keyDown(mounted.frame, { key: "g" });
      await fireEvent.keyDown(mounted.frame, { key: "!", shiftKey: true });
    };
    await shoot();
    expect(mayFire).toHaveBeenCalledTimes(3);
    expect(mounted.helm).not.toHaveBeenCalled();
    mayFire.mockReturnValue(true);
    await shoot();
    expect(mounted.helm.mock.calls).toEqual([["FIRE cannon"], ["FIRE ALL"], ["FIRE cannon"]]);

    await fireEvent.keyDown(mounted.frame, { key: "n" });
    expect(mounted.helm).toHaveBeenCalledWith("SCAN N1");

    mounted.unmount();

    // With no screen to answer for it, the picture fires on nothing but a live hostile
    const alone = mount(raw);
    await tick();
    await fireEvent.keyDown(alone.frame, { key: "g" });
    expect(alone.helm).not.toHaveBeenCalled();
    alone.unmount();
  });

  it("B-450: with no rule armed the picture's odds and mount list send nothing", async () => {
    const m = mount(fixtureFrame({ power: "online", rules: [], weapons_free: false }));
    await tick();
    const slider = screen.getByLabelText("picture auto-fire odds");
    await fireEvent.input(slider, { target: { value: "75" } });
    await fireEvent.change(slider, { target: { value: "75" } });
    await fireEvent.change(screen.getByLabelText("picture auto-fire weapon"), { target: { value: "cannon" } });
    expect(m.helm).not.toHaveBeenCalled();
    await fireEvent.click(document.querySelector("button.wf-btn")!);
    expect(m.helm.mock.calls).toEqual([["FIRE FREE"], ["FIRE cannon WHEN odds >= 75 AND target = best_hostile"]]);
    // Armed: a drag sends the rule once, at its end.
    m.helm.mockClear();
    await fireEvent.input(slider, { target: { value: "80" } });
    await fireEvent.input(slider, { target: { value: "90" } });
    await fireEvent.change(slider, { target: { value: "90" } });
    expect(m.helm.mock.calls).toEqual([["FIRE cannon WHEN odds >= 90 AND target = best_hostile"]]);
    m.unmount();
  });

  it("Wave JJ: hides ground glass overlay in space view, reflects WPN LED offline/dry/hold/ready, clears wrecked weapon armed state, and blocks asteroid rock space fire", async () => {
    localStorage.removeItem("rustmush.cockpit_glass");

    // 1. Online weapons free -> WPN LED ready (#49b6ff)
    const ready = mount(fixtureFrame({ power: "online", weapons_free: true, wreck: false }));
    await tick();
    expect(screen.getByLabelText("cockpit glass overlay")).toBeTruthy();
    const readyWpnLed = document.querySelector("circle[data-wpn-state]");
    expect(readyWpnLed?.getAttribute("data-wpn-state")).toBe("ready");
    expect(readyWpnLed?.getAttribute("fill")).toBe("#49b6ff");

    // Switching into space holotank hides the ground armored cockpit glass overlay
    ready.picture.observeSpaceHolotank({ ship_id: "ship.1", contacts: [] });
    await tick();
    expect(screen.queryByLabelText("cockpit glass overlay")).toBeNull();
    ready.unmount();

    // 2. Weapons hold -> WPN LED hold (#d99b26)
    const hold = mount(fixtureFrame({ power: "online", weapons_free: false, wreck: false }));
    await tick();
    expect(document.querySelector("circle[data-wpn-state]")?.getAttribute("data-wpn-state")).toBe("hold");
    hold.unmount();

    // 3. All weapons dry -> WPN LED dry (#f05252)
    const dryRaw = fixtureFrame({ power: "online", weapons_free: true, wreck: false });
    dryRaw.weapons = dryRaw.weapons.map((w) => ({ ...w, ready: false, rounds: 0, rounds_max: 12 }));
    const dry = mount(dryRaw);
    await tick();
    expect(document.querySelector("circle[data-wpn-state]")?.getAttribute("data-wpn-state")).toBe("dry");
    dry.unmount();

    // 4. Wrecked hull -> WPN LED offline, disabled weapon slots clear .armed and explain wrecked hull
    const wreckRaw = fixtureFrame({ power: "online", weapons_free: true, wreck: true });
    wreckRaw.weapons = [{ ...wreckRaw.weapons[0]!, ready: true, rounds: 10, rounds_max: 12 }];
    wreckRaw.rules = [{ slot: 1, action: "fire" }];
    const wreck = mount(wreckRaw);
    await tick();
    expect(document.querySelector("circle[data-wpn-state]")?.getAttribute("data-wpn-state")).toBe("offline");
    const wreckWpnBtn = document.querySelector("button.wpn-slot-btn") as HTMLButtonElement;
    expect(wreckWpnBtn.disabled).toBe(true);
    expect(wreckWpnBtn.classList.contains("armed")).toBe(false);
    expect(wreckWpnBtn.title).toBe("Hull wrecked — weapons offline");
    const wreckWfBtn = document.querySelector("button.wf-btn") as HTMLButtonElement;
    expect(wreckWfBtn.classList.contains("armed")).toBe(false);
    wreck.unmount();

    // 5. Space cockpit fallback asteroid rock contact blocks offensive z/x/c while allowing r scan
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.spaceHolotankData = null;
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      contacts: [{ id: "rock_jj", label: "Ore Rock A", kind: "rock", relation: "neutral" }],
      fire: {
        lock_id: "rock_jj",
        mounts: [
          { id: "laser_1", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_1", family: "spinal", state: "ready", rounds: 4, rounds_max: 6 },
          { id: "tube_1", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceMode = "space_cockpit";
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    await fireEvent.keyDown(sp.frame, { key: "x" });
    await fireEvent.keyDown(sp.frame, { key: "c" });
    expect(sp.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(sp.frame, { key: "r" });
    expect(sp.helm).toHaveBeenCalledWith("+tac/scan");
    sp.unmount();
  });

  it("Wave JP: wrecked ship hull (hull_pct: 0) blocks PictureView space order hotkeys z/x/c/r/p", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceCockpit(noOrders({
      seated: true,
      hull_pct: 0,
      fire: {
        lock_id: "raider_jp",
        mounts: [
          { id: "laser_jp", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_jp", family: "spinal", state: "ready", rounds: 4, rounds_max: 6 },
          { id: "tube_jp", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
        ],
      },
    }, "This ship is disabled."));
    sp.picture.spaceMode = "space_cockpit";
    await tick();

    sp.helm.mockClear();
    for (const key of ["z", "x", "c", "r", "p", "P"]) {
      await fireEvent.keyDown(sp.frame, { key });
    }
    expect(sp.helm).not.toHaveBeenCalled();
    sp.unmount();
  });

  it("Wave JU: wrecked ground hull clears canopy LCK LED, zeroes visor armor quads/hull, and shows Optics Offline", async () => {
    localStorage.removeItem("rustmush.cockpit_glass");
    const raw = fixtureFrame({ power: "online", weapons_free: true, wreck: true });
    raw.lock_designator = raw.contacts[0]?.designator ?? "B1";
    raw.sections = [
      {
        id: "hull",
        condition: "scarred",
        internals: 70,
        internals_max: 100,
        facets: [
          { id: "front", armor: 60, armor_max: 100 },
          { id: "left", armor: 80, armor_max: 100 },
          { id: "right", armor: 80, armor_max: 100 },
          { id: "rear", armor: 80, armor_max: 100 },
        ],
      },
    ];
    const mounted = mount(raw);
    await tick();

    expect(document.querySelector("circle[data-lock-state]")?.getAttribute("data-lock-state")).toBe("none");
    expect(document.querySelector(".visor-rf-lock")?.textContent).toBe("Hull Wrecked · Optics Offline");
    expect(document.body.textContent).toContain("Hull 0%");
    expect(document.body.textContent).toContain("Wrecked");
    const quads = [...document.querySelectorAll(".vv-quad")];
    expect(quads.length).toBe(4);
    for (const q of quads) {
      expect(q.textContent).toMatch(/^[FLRA]0$/);
      expect(q.getAttribute("data-tone")).toBe("danger");
    }

    mounted.unmount();
  });

  it("Wave JV: wrecked ship hull draws every docking control off, with the server's reason, and its keys send nothing", async () => {
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceCockpit(noOrders({
      seated: true,
      hull_pct: 0,
      fire: { lock_id: "bay_jv", mounts: [] },
    }, "Her drive is down."));
    sp.picture.spaceCockpitData ??= withOrders({ seated: true });
    sp.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.jv.web",
      target_label: "Ceres Bay 2",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 700,
      vz_mmps: 300,
      pitch_mdeg: 0,
      yaw_mdeg: 0,
      roll_mdeg: 0,
      dampeners_on: true,
    });
    await tick();

    expect(document.querySelector(".dock-danger-pill[data-hull-wrecked='true']")?.textContent).toContain("Hull Wrecked");
    expect(document.querySelector(".dock-gate-count")?.getAttribute("data-capture-ready")).toBeNull();
    for (const label of [
      "Trans Up (W)",
      "Trans Down (S)",
      "Trans Left (A)",
      "Trans Right (D)",
      "Pitch Up (↑)",
      "Pitch Down (↓)",
      "Yaw Left (←)",
      "Yaw Right (→)",
      "Roll CCW (Q)",
      "Roll CW (E)",
      "Closure + (R)",
      "Closure − (F)",
      "Dampeners (X)",
    ]) {
      const btn = screen.getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, label).toBe(true);
      expect(btn.title, label).toBe("Her drive is down.");
    }

    sp.helm.mockClear();
    for (const key of ["w", "a", "s", "d", "q", "e", "r", "f", "x", "ArrowUp", "ArrowLeft"]) {
      await fireEvent.keyDown(sp.frame, { key });
    }
    expect(sp.helm).not.toHaveBeenCalled();

    const abortBtn = screen.getByRole("button", { name: "abort 6-DOF docking" }) as HTMLButtonElement;
    expect([abortBtn.disabled, abortBtn.title]).toEqual([true, "Her drive is down."]);
    sp.unmount();
  });

  it("Wave KC: wrecked ground cockpit picture header shows Vehicle destroyed tooltip on weapons-free toggle and clears dry weapon slot danger class", async () => {
    const raw = fixtureFrame();
    raw.wreck = true;
    raw.weapons = [
      { ...raw.weapons[0]!, id: "cannon", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 12, armed: null },
    ];
    const mounted = mount(raw);
    await tick();

    const wfControls = screen.getByLabelText("picture weapons free controls");
    const wfBtn = wfControls.querySelector("button.wf-btn") as HTMLButtonElement;
    expect(wfBtn.disabled).toBe(true);
    expect(wfBtn.title).toBe("Vehicle destroyed");

    const wpnSlots = screen.getByLabelText("weapon quick-fire slots");
    const slotBtn = wpnSlots.querySelector("button.wpn-slot-btn") as HTMLButtonElement;
    expect(slotBtn.disabled).toBe(true);
    expect(slotBtn.classList.contains("danger")).toBe(false);
    expect(slotBtn.title).toBe("Hull wrecked — weapons offline");

    mounted.unmount();
  });

  it("Wave KI: Space mode hides ground weapons-free/quick-fire header controls, blocks offensive weapon keys during active docking, and clears wrecked docking gate ok/danger states", async () => {
    const sp = mount(fixtureFrame());
    await settle();

    // 1. Ground mode renders weapons-free & quick-fire controls; entering space docking hides them
    expect(screen.getByLabelText("picture weapons free controls")).toBeTruthy();
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 90,
      fire: {
        lock_id: "raider_ki",
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 6 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 2, rounds_max: 4 },
        ],
      },
    }, { "+tac/beam": "Held.", "+tac/torp": "Held.", "+tac/railgun": "Held." }));
    sp.picture.spaceCockpitData ??= withOrders({ seated: true });
    sp.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.ki.web",
      target_label: "Ceres Bay 2",
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: 700,
      vz_mmps: 300,
      pitch_mdeg: 0,
      yaw_mdeg: 0,
      roll_mdeg: 0,
      dampeners_on: true,
    });
    await tick();
    expect(screen.queryByLabelText("picture weapons free controls")).toBeNull();
    expect(screen.queryByLabelText("weapon quick-fire slots")).toBeNull();

    // 2. Peeking at Space Canopy/Holo-Tank while 6-DOF docking is active still blocks offensive weapon keys (z/x/c) while keeping Scan (r) usable
    sp.picture.spaceMode = "space_cockpit";
    await tick();
    sp.helm.mockClear();
    for (const k of ["z", "x", "c"]) {
      await fireEvent.keyDown(sp.frame, { key: k });
    }
    expect(sp.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(sp.frame, { key: "r" });
    expect(sp.helm).toHaveBeenCalledWith("+tac/scan");

    // 3. Wrecked ship hull in 6-DOF docking clears ok/danger classes on gate pills and replaces alignment coach hint
    sp.picture.spaceMode = "docking";
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 0,
      fire: { lock_id: "raider_ki", mounts: [] },
    }));
    await tick();
    const gatePills = Array.from(document.querySelectorAll(".dock-gate-pill"));
    expect(gatePills.length).toBe(5);
    for (const pill of gatePills) {
      expect(pill.classList.contains("ok")).toBe(false);
      expect(pill.classList.contains("danger")).toBe(false);
    }
    expect(screen.getByLabelText("docking alignment guidance").textContent).toBe(
      "Thrusters offline — abort dock (Backspace)",
    );

    sp.unmount();
  });

  it("Wave KJ: wrecked ground cockpit clears canopy lock label, dims PWR LED, and suppresses visor clock position and impact callout", async () => {
    const raw = fixtureFrame();
    raw.wreck = true;
    raw.power = "online";
    raw.lock_designator = "B1";
    raw.contacts = [
      {
        designator: "B1",
        alias: null,
        class: "tank",
        bearing_deg: 0,
        relative_deg: 0,
        band: "short",
        range_m: 320,
        age_ms: 0,
        age_s: 0,
        moving: false,
        cell: [16, 10],
        friendly: false,
        relation: "hostile",
        party: "B",
        condition: null,
        aspect: "front",
        reads_dead: false,
        odds: [{ weapon: "cannon", p_permille: 600, percent: 60 }],
        fatal: null,
      },
    ];
    raw.notices = [
      { kind: "hit_taken", section: "turret", destroyed: true, spent: false } as unknown as (typeof raw.notices)[number],
    ];
    const mounted = mount(raw);
    await tick();

    // Canopy strut PWR LED is dimmed gray and lock text reads NO LCK
    const pwrLed = document.querySelector("circle[data-power-cold]");
    expect(pwrLed?.getAttribute("fill")).toBe("#566374");
    const lockTxt = document.querySelector("text[data-lock-state]");
    expect(lockTxt?.textContent).toBe("NO LCK");

    // Rangefinder suppresses clock position suffix and incoming impact callout on wreck
    expect(screen.queryByLabelText("visor incoming impact callout")).toBeNull();
    expect(screen.getByLabelText("gunner visor rangefinder").textContent).not.toContain("o'clock");

    mounted.unmount();
  });

  it("Wave KU: guards unarmed hull volley/auto-fire/WPN LED, blocks immobile heading-tape click, shows starting PWR LED amber, and canonicalizes space docking weapon guard", async () => {
    localStorage.removeItem("rustmush.cockpit_glass");

    // 1. Unarmed hull: blocks g volley & F auto-fire, disables wf-btn, and dims WPN LED offline
    const unarmed = mount(
      fixtureFrame({
        power: "online",
        wreck: false,
        rules: [],
        weapons: [],
      }),
    );
    await tick();
    expect(document.querySelector("circle[data-wpn-state]")?.getAttribute("data-wpn-state")).toBe("offline");
    const wfBtn = document.querySelector("button.wf-btn") as HTMLButtonElement;
    expect(wfBtn.disabled).toBe(true);
    expect(wfBtn.title).toBe("No weapons mounted");
    await fireEvent.keyDown(unarmed.frame, { key: "g" });
    await fireEvent.keyDown(unarmed.frame, { key: "F", shiftKey: true });
    expect(unarmed.helm).not.toHaveBeenCalled();
    unarmed.unmount();

    // 2. Starting reactor: canopy PWR LED displays amber starting state instead of online green
    const starting = mount(fixtureFrame({ power: "starting", wreck: false }));
    await tick();
    const pwrLed = document.querySelector("circle[data-power-state]");
    expect(pwrLed?.getAttribute("data-power-state")).toBe("starting");
    expect(pwrLed?.getAttribute("fill")).toBe("#f0b44c");
    starting.unmount();

    // 3. Immobile hull: clicking the cockpit HUD heading tape does not issue HEADING steer orders
    const imm = mount(fixtureFrame({ immobile: true, power: "online", wreck: false }));
    await settle();
    await frameTime();
    const canvas = document.querySelector("canvas") as HTMLCanvasElement;
    canvas.getBoundingClientRect = () =>
      ({ left: 0, top: 0, width: 1000, height: 500 }) as DOMRect;
    await fireEvent.click(canvas, { clientX: 650, clientY: 25 });
    expect(imm.helm).not.toHaveBeenCalled();
    imm.unmount();

    // 4. A closed docking payload blocks no key of the canopy
    const sp = mount(fixtureFrame());
    await settle();
    sp.picture.observeSpaceCockpit(withOrders({
      seated: true,
      hull_pct: 90,
      fire: {
        lock: { id: "raider_1", label: "Raider", range_m: 14000, facet: "front" },
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    }));
    sp.picture.spaceDockingData = { active: false, closed: true };
    sp.picture.spaceMode = "space_cockpit";
    await tick();
    sp.helm.mockClear();
    await fireEvent.keyDown(sp.frame, { key: "z" });
    expect(sp.helm).toHaveBeenCalledWith("+tac/beam");

    sp.unmount();
  });

  it("Wave LL: PictureView disables auto-fire arming and F hotkey on cold/starting reactor (keeping disarm live) and shows Damp: Offline on wrecked 6-DOF dock", async () => {
    // 1. Cold reactor with unarmed rule disables wf button, select, slider & blocks Shift+F
    const cold = mount(
      fixtureFrame({
        power: "off",
        wreck: false,
        rules: [],
      }),
    );
    await tick();
    const wfControls = screen.getByLabelText("picture weapons free controls");
    const wfBtn = wfControls.querySelector("button.wf-btn") as HTMLButtonElement;
    const wfSel = screen.getByLabelText("picture auto-fire weapon") as HTMLSelectElement;
    const wfSlider = screen.getByLabelText("picture auto-fire odds") as HTMLInputElement;
    expect(wfBtn.disabled).toBe(true);
    expect(wfBtn.title).toBe("Reactor offline — click Startup");
    expect(wfSel.disabled).toBe(true);
    expect(wfSlider.disabled).toBe(true);
    cold.helm.mockClear();
    await fireEvent.keyDown(cold.frame, { key: "F", shiftKey: true });
    expect(cold.helm).not.toHaveBeenCalled();
    cold.unmount();

    // 2. Starting reactor with already-armed fire rule keeps disarm enabled
    const armedBoot = mount(
      fixtureFrame({
        power: "starting",
        wreck: false,
        rules: [{ slot: 2, rule: { action: "fire" }, text: "fires ALL" }],
      }),
    );
    await tick();
    const disarmBtn = screen
      .getByLabelText("picture weapons free controls")
      .querySelector("button.wf-btn") as HTMLButtonElement;
    expect(disarmBtn.disabled).toBe(false);
    armedBoot.helm.mockClear();
    await fireEvent.click(disarmBtn);
    expect(armedBoot.helm).toHaveBeenCalledWith("MIND RULE 2 OFF");
    armedBoot.unmount();

    // 3. Wrecked ship 6-DOF docking HUD displays Damp: Offline instead of Coupled
    const dock = mount(fixtureFrame());
    await settle();
    dock.picture.observeSpaceCockpit(withOrders({ seated: true, hull_pct: 0 }));
    dock.picture.spaceCockpitData ??= withOrders({ seated: true });
    dock.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.ll.web",
      target_label: "Ceres Bay 4",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 400, vz_mmps: 200, dampeners: true },
    });
    dock.picture.spaceMode = "docking";
    await tick();
    const dockHud = screen.getByLabelText("6-DOF docking alignment telemetry");
    expect(dockHud.textContent).toContain("Damp: Offline");
    expect(dockHud.textContent).not.toContain("Damp: Coupled");
    dock.unmount();
  });

  it("Wave LP: PictureView guards the docking keys by their row, and f (fire gate) & m (EMCON) hotkeys when cold/unarmed/dry", async () => {
    // 1. With the session's row off the thruster keys send nothing
    const dock = mount(fixtureFrame());
    await settle();
    dock.picture.observeSpaceCockpit(noOrders({ seated: true, hull_pct: 0 }, "Her drive is down."));
    dock.picture.spaceCockpitData ??= withOrders({ seated: true });
    dock.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.lp.web",
      target_label: "Ceres Bay 8",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 400, vz_mmps: 200, dampeners: true },
    });
    dock.picture.spaceMode = "docking";
    await tick();

    dock.helm.mockClear();
    await fireEvent.keyDown(dock.frame, { key: "w" });
    await fireEvent.keyDown(dock.frame, { key: "x" });
    expect(dock.helm).not.toHaveBeenCalled();

    dock.unmount();

    // 2. Cold reactor blocks both f (fire gate) and m (EMCON) hotkeys
    const cold = mount(
      fixtureFrame({
        power: "off",
        wreck: false,
        ecm: "on",
        weapons_free: true,
      }),
    );
    await tick();
    cold.helm.mockClear();
    await fireEvent.keyDown(cold.frame, { key: "f" });
    await fireEvent.keyDown(cold.frame, { key: "m" });
    expect(cold.helm).not.toHaveBeenCalled();
    cold.unmount();

    // 3. Online reactor with all-dry weapons blocks f (fire gate) while allowing m (EMCON)
    const dry = mount(
      fixtureFrame({
        power: "online",
        wreck: false,
        ecm: "on",
        weapons_free: true,
        weapons: [
          { id: "cannon", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 12, heat_per_shot: 0, armed: null },
        ],
      }),
    );
    await tick();
    dry.helm.mockClear();
    await fireEvent.keyDown(dry.frame, { key: "f" });
    expect(dry.helm).not.toHaveBeenCalled();
    await fireEvent.keyDown(dry.frame, { key: "m" });
    expect(dry.helm).toHaveBeenCalledWith("EMCON off");
    dry.unmount();
  });
});
