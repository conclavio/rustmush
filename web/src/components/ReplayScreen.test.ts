// @vitest-environment jsdom
//
// ReplayScreen mounted (16b cut I.2; 16c N9, Q37): the committed replay of
// match 7 on its ground, both sides by callsign, the header saying so, the
// label saying when the canvas is drawing between keyframes — and nothing on
// the screen that the document did not carry. The app handed to it is the
// replay store plus DECOYS in the stores a careless screen might join a unit
// to a name through (who, presence, the unit feed): a name and an object number
// that must never appear.
//
// jsdom has no 2D canvas; `getContext` answers a context whose every drawing
// call is a no-op spy (the cockpit's test pins the paint itself).

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { onlyReaches } from "./reach";
import ReplayScreen from "./ReplayScreen.svelte";
import { COCKPIT_VIEW_CELLS } from "$lib/cockpit";
import type { GameApp } from "$lib/game.svelte";
import { loadPictureHd } from "$lib/picture";
import { composeReplayWindow, frameAt, WAITING_FOR_THE_REPLAY } from "$lib/replay";
import { ReplayStore } from "$lib/stores/replay.svelte";

const read = (dir: string, name: string): Record<string, unknown> =>
  JSON.parse(readFileSync(resolve(process.cwd(), `src/lib/fixtures/${dir}`, name), "utf8")) as Record<
    string,
    unknown
  >;

let original: typeof HTMLCanvasElement.prototype.getContext;

beforeEach(() => {
  original = HTMLCanvasElement.prototype.getContext;
  HTMLCanvasElement.prototype.getContext = function () {
    const ctx: Record<string, unknown> = { fillStyle: "", strokeStyle: "", font: "", lineWidth: 1 };
    for (const op of [
      "fillRect",
      "fillText",
      "strokeText",
      "arc",
      "beginPath",
      "fill",
      "stroke",
      "clearRect",
      "drawImage",
      "strokeRect",
    ]) {
      ctx[op] = vi.fn();
    }
    return ctx;
  } as unknown as typeof HTMLCanvasElement.prototype.getContext;
});

afterEach(() => {
  HTMLCanvasElement.prototype.getContext = original;
});

/** Mount on a replay store with the decoys beside it. */
function mount(): { replay: ReplayStore } {
  const replay = new ReplayStore();
  // The screen touches nothing on the app but the replay (16b cut I.2): the
  // decoys sit beside it, and every mount refuses any other member.
  const { app } = onlyReaches(
    {
      replay,
      who: { entries: [{ name: "Decoy Pilot", id: "#909" }] },
      presence: { thinking: [{ name: "Decoy Pilot" }] },
      unit: { view: { object: { id: "#909", name: "Decoy Tank" } } },
    } as unknown as GameApp,
    ["replay"],
  );
  render(ReplayScreen, { props: { app } });
  return { replay };
}

async function opened(): Promise<{ replay: ReplayStore }> {
  const m = mount();
  m.replay.applyGrid(read("replay", "replay_window.json"), 5);
  m.replay.applyDocument({
    schema: { id: "arena.replay", version: 1, shape: "replay" },
    ...read("replay", "replay.json"),
  });
  m.replay.applyMap(read("cockpit", "arena_map.json"));
  await tick();
  return m;
}

describe("ReplayScreen mounted", () => {
  it("waits for the document before anything", async () => {
    const { replay } = mount();
    replay.applyGrid(read("replay", "replay_window.json"), 5);
    await tick();
    expect(screen.getByText(WAITING_FOR_THE_REPLAY)).toBeTruthy();
    expect(document.querySelector("canvas")).toBeNull();
  });

  it("shows both sides by callsign, says so, and names nothing the document does not carry", async () => {
    await opened();
    const body = document.body.textContent ?? "";
    expect(body).toContain(
      "Replay of match 7 — aborted — both sides are shown: this match is over.",
    );
    const units = [...document.querySelectorAll("button.unit")].map((b) => b.textContent);
    expect(units).toEqual(["RA", "RB", "BA", "BB"]);
    expect(body).toContain("Keyframe 2 of 3 (0:05): the arena's own positions.");
    expect(document.querySelector("canvas")).not.toBeNull();
    const range = document.querySelector('input[type="range"]') as HTMLInputElement;
    expect(range.max).toBe("10000");
    expect(range.step).toBe("100");
    for (const decoy of ["Decoy", "#909", "Decoy Tank"]) {
      expect(body).not.toContain(decoy);
    }
    expect(body).not.toMatch(/#\d/);
  });

  it("says it is drawing between keyframes off a keyframe, and lists what happened by then", async () => {
    const { replay } = await opened();
    const range = document.querySelector('input[type="range"]') as HTMLInputElement;
    await fireEvent.input(range, { target: { value: "7500" } });
    await tick();
    expect(replay.cursorMs).toBe(7500);
    const body = document.body.textContent ?? "";
    expect(body).toContain("Between keyframes 2 and 3: drawn, not recorded.");
    expect(body).toContain("0:06  RA at BA: hit");
    expect(body).toContain("0:07  BB wrecked");
    expect(body).not.toContain("0:08  BA at RA: miss");
  });

  it("moves the focus from a unit's button, and plays to the end at 1×", async () => {
    vi.useFakeTimers();
    try {
      const { replay } = await opened();
      const units = [...document.querySelectorAll("button.unit")];
      await fireEvent.click(units[2]!);
      expect(replay.focus).toBe(2);
      await fireEvent.click(screen.getByRole("button", { name: "play" }));
      expect(replay.playing).toBe(true);
      vi.advanceTimersByTime(1_000);
      expect(replay.cursorMs).toBe(6000);
      vi.advanceTimersByTime(10_000);
      expect(replay.cursorMs).toBe(10000);
      expect(replay.playing).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it("cycles between overview, tactical, and cockpit views via v key and buttons", async () => {
    await opened();
    const viewBtns = [...document.querySelectorAll("button.view-btn")];
    expect(viewBtns.map((b) => b.textContent)).toEqual(["overview", "tactical", "cockpit"]);
    expect(viewBtns[0]?.classList.contains("active")).toBe(true);

    // A native dialog, such as a question from the server, keeps the key.
    const native = document.createElement("dialog");
    native.open = true;
    document.body.append(native);
    await fireEvent.keyDown(window, { key: "v" });
    await tick();
    expect(viewBtns[0]?.classList.contains("active")).toBe(true);
    native.remove();

    await fireEvent.keyDown(window, { key: "v" });
    await tick();
    expect(viewBtns[1]?.classList.contains("active")).toBe(true);

    await fireEvent.keyDown(window, { key: "v" });
    await tick();
    expect(viewBtns[2]?.classList.contains("active")).toBe(true);

    await fireEvent.click(viewBtns[0]!);
    await tick();
    expect(viewBtns[0]?.classList.contains("active")).toBe(true);
  });

  it("supports 640p/1280p HD toggle, tactical zoom controls, and cockpit look swing", async () => {
    localStorage.removeItem("rustmush.pictureHd");
    await opened();
    const viewBtns = [...document.querySelectorAll("button.view-btn")];

    // Switch to tactical (iso25d)
    await fireEvent.click(viewBtns[1]!);
    await tick();
    const canvas = document.querySelector("canvas") as HTMLCanvasElement;
    expect(canvas.width).toBe(640);
    expect(canvas.height).toBe(480);

    // Toggle HD mode (640p -> 1280p)
    const hdBtn = screen.getByRole("button", { name: "640p" });
    await fireEvent.click(hdBtn);
    await tick();
    expect(screen.getByRole("button", { name: "1280p" })).toBeTruthy();
    expect(canvas.width).toBe(1280);
    expect(canvas.height).toBe(720);
    expect(localStorage.getItem("rustmush.pictureHd")).toBe("on");

    // Zoom controls in tactical view + Wave FP min/max boundary disable guards
    const replayZoomOut = screen.getByRole("button", { name: "zoom out" }) as HTMLButtonElement;
    const replayZoomIn = screen.getByRole("button", { name: "zoom in" }) as HTMLButtonElement;
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("100%");
    expect(replayZoomOut.disabled).toBe(false);
    expect(replayZoomIn.disabled).toBe(false);
    await fireEvent.click(replayZoomOut);
    await fireEvent.click(replayZoomOut);
    await tick();
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("50%");
    expect(replayZoomOut.disabled).toBe(true);
    for (let zi = 0; zi < 6; zi++) {
      await fireEvent.click(replayZoomIn);
    }
    await tick();
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("200%");
    expect(replayZoomIn.disabled).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "reset zoom" }));
    await tick();
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("100%");
    await fireEvent.click(replayZoomIn);
    await tick();
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("125%");
    await fireEvent.keyDown(window, { key: "-" });
    await tick();
    expect(screen.getByRole("button", { name: "reset zoom" }).textContent).toBe("100%");

    // Switch to cockpit (first_person) and swing look via q/e/c
    await fireEvent.click(viewBtns[2]!);
    await tick();
    expect(screen.queryByRole("button", { name: "recentre look" })).toBeNull();
    await fireEvent.keyDown(window, { key: "e" });
    await tick();
    expect(screen.getByRole("button", { name: "recentre look" }).textContent).toBe("look 15°");
    await fireEvent.keyDown(window, { key: "c" });
    await tick();
    expect(screen.queryByRole("button", { name: "recentre look" })).toBeNull();

    localStorage.removeItem("rustmush.pictureHd");
  });

  it("shares the HD choice with the cockpit's picture, and reads its own older words (B-463)", async () => {
    const hdButton = (): HTMLElement => screen.getByRole("button", { name: /^(640p|1280p)$/ });
    // The button is on the tactical view.
    const openedTactical = async (): Promise<void> => {
      cleanup();
      await opened();
      await fireEvent.click(document.querySelectorAll("button.view-btn")[1]!);
    };
    for (const [saved, label] of [
      ["on", "1280p"], // the cockpit's words
      ["off", "640p"],
      ["1", "1280p"], // what the replay wrote before
      ["0", "640p"],
    ] as const) {
      localStorage.setItem("rustmush.pictureHd", saved);
      expect(loadPictureHd(true), saved).toBe(label === "1280p");
      await openedTactical();
      expect(hdButton().textContent, saved).toBe(label);
    }

    // HD off in the replay: the cockpit, whose own default is HD, opens without it.
    localStorage.setItem("rustmush.pictureHd", "on");
    await openedTactical();
    await fireEvent.click(hdButton());
    expect(hdButton().textContent).toBe("640p");
    expect(loadPictureHd(true)).toBe(false);
    localStorage.removeItem("rustmush.pictureHd");
    expect(loadPictureHd(true)).toBe(true);
  });

  it("Wave AB: supports playback speed presets, team filtering, timeline event pins, and combat scorecard", async () => {
    vi.useFakeTimers();
    try {
      const { replay } = await opened();
      // Cycle speed 1x -> 2x and verify double-speed stepping
      const speedBtn = screen.getByRole("button", { name: "playback speed" });
      expect(speedBtn.textContent).toBe("1x");
      await fireEvent.click(speedBtn);
      await tick();
      expect(speedBtn.textContent).toBe("2x");

      await fireEvent.click(screen.getByRole("button", { name: "play" }));
      vi.advanceTimersByTime(1_000);
      expect(replay.cursorMs).toBe(7000);
      await fireEvent.click(screen.getByRole("button", { name: "pause" }));

      // Scorecard reflects hits/wrecks at cursorMs = 7000
      const sc = screen.getByLabelText("replay combat scorecard");
      expect(sc.textContent).toContain("Red");
      expect(sc.textContent).toContain("Blue");
      expect(sc.textContent).toContain("Top Gun: RA, 1/1 shots hit (100%), 0 kills");
      expect(screen.getByLabelText("match score").textContent).toBe(
        "Red: 1/1 shots hit (100%), 0 kills · Blue: 0/1 shots hit (0%), 0 kills",
      );
      expect(screen.getByLabelText("units").textContent).toContain("0/1 shots hit (0%), 0 kills");

      // Clickable timeline pin jumps directly to that combat moment
      const pinBtn = screen.getByRole("button", { name: "Jump to RA hit BA" });
      await fireEvent.click(pinBtn);
      expect(replay.cursorMs).toBe(6000);

      // Wave AM: shot outcome filter & clickable shot/wreck seek buttons
      replay.seek(9000);
      await tick();
      await fireEvent.click(screen.getByRole("button", { name: "Filter hits shots" }));
      await tick();
      const shotsPane = screen.getByLabelText("shots");
      expect(shotsPane.textContent).toContain("0:06  RA at BA: hit");
      expect(shotsPane.textContent).not.toContain("0:08  BA at RA: miss");
      await fireEvent.click(screen.getByRole("button", { name: /0:06\s+RA at BA: hit/ }));
      expect(replay.cursorMs).toBe(6000);
      replay.seek(9000);
      await tick();
      await fireEvent.click(screen.getByRole("button", { name: /0:07\s+BB wrecked/ }));
      expect(replay.cursorMs).toBe(7000);

      // Team filter narrows displayed unit roster cleanly
      await fireEvent.click(screen.getByRole("button", { name: "Filter red units" }));
      await tick();
      const redUnits = [...document.querySelectorAll("button.unit")].map((b) => b.textContent);
      expect(redUnits).toEqual(["RA", "RB"]);

      // Wave AX: keyboard playback shortcuts (Space, ArrowRight, r) & collapsible Keys ? strip
      await fireEvent.keyDown(window, { key: " " });
      await tick();
      expect(replay.playing).toBe(true);
      await fireEvent.keyDown(window, { key: " " });
      await tick();
      expect(replay.playing).toBe(false);

      await fireEvent.keyDown(window, { key: "r" });
      await tick();
      expect(replay.cursorMs).toBe(0);
      await fireEvent.keyDown(window, { key: "ArrowRight" });
      await tick();
      expect(replay.cursorMs).toBe(5000);

      await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
      await tick();
      const keysStrip = screen.getByLabelText("replay keyboard shortcuts");
      expect(keysStrip.textContent).toContain("Play/Pause");

      // B-319: a refused copy shows the report, and the button does not say that it was copied.
      // jsdom draws no `<dialog>`.
      HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
        this.open = true;
      };
      Object.defineProperty(navigator, "clipboard", { value: undefined, configurable: true });
      await fireEvent.click(screen.getByLabelText("copy replay after action report"));
      expect(((await screen.findByLabelText("text to copy")) as HTMLTextAreaElement).value).toContain("Match 7: ");
      expect(screen.getByLabelText("copy replay after action report").textContent).toBe("Copy AAR");
      document.querySelector("dialog[aria-label='Copy by hand']")!.dispatchEvent(new Event("close"));

      // Wave CF: 1-click Copy AAR button formats and copies battle after-action report
      let copiedText = "";
      Object.defineProperty(navigator, "clipboard", {
        value: {
          writeText: vi.fn(async (txt: string) => {
            copiedText = txt;
          }),
        },
        configurable: true,
      });
      // B-119: copied from the first keyframe, it still gives the whole match's score
      const copyBtn = screen.getByLabelText("copy replay after action report");
      replay.seek(0);
      await tick();
      await fireEvent.click(copyBtn);
      const fromTheStart = copiedText;
      expect(fromTheStart).toContain("left: 1/1 shots hit (100%), 0 kills. Blue");
      replay.seek(9000);
      await tick();
      await fireEvent.click(copyBtn);
      await tick();
      expect(copiedText).toBe(fromTheStart);
      expect(copiedText).toContain("Match 7: aborted. Red, 2 of 2 left: ");
      expect(copiedText).toContain("Red");
      expect(copiedText).toContain("Blue");
      expect(copiedText).toContain("Top Gun:");
      await vi.waitFor(() => expect(copyBtn.textContent).toBe("Copied AAR"));
      expect(copyBtn.classList.contains("active")).toBe(true);
      expect(copyBtn.getAttribute("aria-pressed")).toBe("true");

      // Wave CL: Live event filter counts & per-side team lead badge
      expect(screen.getByRole("button", { name: "Filter all shots" }).textContent).toMatch(/^all \(\d+\)$/);
      expect(screen.getByRole("button", { name: "Filter hits shots" }).textContent).toMatch(/^hits \(\d+\)$/);
      expect(screen.getByRole("button", { name: "Filter focus shots" }).textContent).toMatch(/^focus \(\d+\)$/);
      expect(screen.getByLabelText("replay team lead").textContent).toMatch(/^(Red \+\d+|Blue \+\d+|Tied)$/);

      // Wave CR: Live playback completion percentage & remaining duration readout beside clock
      expect(screen.getByLabelText("replay playback progress").textContent).toMatch(/^\d+% · -\d+:\d{2}$/);

      // Wave CS: 1-click Follow Top Gun button focuses the match MVP unit and marks itself following
      const topGunBtn = screen.getByRole("button", { name: "focus top gun unit" });
      replay.focus = 1;
      await tick();
      await fireEvent.click(topGunBtn);
      await tick();
      expect(topGunBtn.classList.contains("following")).toBe(true);
      expect(topGunBtn.getAttribute("aria-pressed")).toBe("true");

      // Wave CW: Replay roster team filter buttons surface live unit counts
      expect(screen.getByRole("button", { name: "Filter all units" }).textContent).toMatch(/^all \(\d+\)$/);
      expect(screen.getByRole("button", { name: "Filter red units" }).textContent).toMatch(/^red \(\d+\)$/);
      expect(screen.getByRole("button", { name: "Filter blue units" }).textContent).toMatch(/^blue \(\d+\)$/);

      // Wave DC: 1-click next wreck button skips straight to wreck timestamp (7000ms -> 70%)
      replay.seek(0);
      await tick();
      await fireEvent.click(screen.getByRole("button", { name: "next wreck" }));
      await tick();
      expect(replay.cursorMs).toBe(7000);
      expect(screen.getByLabelText("replay playback progress").textContent).toBe("70% · -0:03");

      // Wave CZ: 1-click End button pauses playback and jumps directly to final frame (100%)
      await fireEvent.click(screen.getByRole("button", { name: "jump to end of replay" }));
      await tick();
      expect(screen.getByLabelText("replay playback progress").textContent).toBe("100% · -0:00");
      // Wave DI: 1-click prev wreck button steps backward from match end directly to wreck (7000ms)
      await fireEvent.click(screen.getByRole("button", { name: "previous wreck" }));
      await tick();
      expect(replay.cursorMs).toBe(7000);
      // Wave DM: Replay transport bar renders live keyframe index counter (`KF X/N`)
      expect(screen.getByLabelText("replay keyframe index").textContent).toMatch(/^KF \d+\/\d+$/);

      // Wave DX: 1-click prev/next focus unit buttons and Tab / Shift+Tab cycling
      replay.focus = 0;
      await tick();
      await fireEvent.click(screen.getByRole("button", { name: "next focus unit" }));
      await tick();
      expect(replay.focus).toBe(1);
      await fireEvent.click(screen.getByRole("button", { name: "previous focus unit" }));
      await tick();
      expect(replay.focus).toBe(0);
      await fireEvent.keyDown(window, { key: "Tab" });
      await tick();
      expect(replay.focus).toBe(1);
      await fireEvent.keyDown(window, { key: "Tab", shiftKey: true });
      await tick();
      expect(replay.focus).toBe(0);

      // Wave ET: playback speed active highlight & 0:00 / End scrub boundary disabled states
      expect(speedBtn.classList.contains("active")).toBe(true);
      expect(speedBtn.getAttribute("aria-pressed")).toBe("true");
      replay.seek(0);
      await tick();
      expect((screen.getByRole("button", { name: "restart replay" }) as HTMLButtonElement).disabled).toBe(true);
      expect((screen.getByRole("button", { name: "rewind ten seconds" }) as HTMLButtonElement).disabled).toBe(true);
      expect((screen.getByRole("button", { name: "forward ten seconds" }) as HTMLButtonElement).disabled).toBe(false);
      expect((screen.getByRole("button", { name: "jump to end of replay" }) as HTMLButtonElement).disabled).toBe(false);
      // Wave FH: +10s and End disable at final frame while -10s enables
      replay.seek(replay.doc!.end_ms);
      await tick();
      expect((screen.getByRole("button", { name: "rewind ten seconds" }) as HTMLButtonElement).disabled).toBe(false);
      expect((screen.getByRole("button", { name: "forward ten seconds" }) as HTMLButtonElement).disabled).toBe(true);
      expect((screen.getByRole("button", { name: "jump to end of replay" }) as HTMLButtonElement).disabled).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });
});

// The live picture (16b cut I.4; 16c N10): the same screen in LIVE mode — no
// scrubber and no play, the label that says what it is, a status pane in
// place of the shots and the wrecks, and the object numbers the picture
// carries (a staff surface).
describe("ReplayScreen mounted live", () => {
  it("draws the picture with no scrubber, says it is live, and names each unit's number", async () => {
    const { replay } = mount();
    replay.applyObserver(
      {
        schema: { id: "arena.observer", version: 1, retain: "latest" },
        match: 7,
        now_ms: 90_000,
        tempo: "engaged",
        floor_ms: null,
        cell_cm: 1_000,
        width: 96,
        height: 64,
        in_flight: 2,
        units: [
          ["RA", "R", 6, 4, 90, 301, "pm"],
          ["BA", "B", 20, 14, 270, 302, "ph"],
        ],
      },
      5,
      0,
    );
    replay.applyMap(read("cockpit", "arena_map.json"));
    await tick();
    const body = document.body.textContent ?? "";
    expect(body).toContain("Watching 7 — 1:30 (live)");
    expect(body).toContain("Live: the arena's own positions, at most once an arena second.");
    expect(screen.getByLabelText("live observer team tally").textContent).toContain(
      "Red 1 vs Blue 1 · In flight: 2 · Tied",
    );
    expect(document.querySelector('input[type="range"]')).toBeNull();
    expect(screen.queryByRole("button", { name: "play" })).toBeNull();
    expect(document.querySelector("canvas")).not.toBeNull();
    for (const line of ["Match 7  engaged", "Live, at most once a second.", "In flight: 2", "@arena/watch off stops it."]) {
      expect(body).toContain(line);
    }
    expect(body).toContain("#301  machine");
    expect(body).toContain("#302  pilot  held");
    expect(body).not.toContain("No shots yet.");
    // Still nothing from the decoys beside it.
    expect(body).not.toContain("Decoy");
    expect(body).not.toContain("#909");
  });

  it("draws the zone of a running hold match, and none in a match without one (B-468)", async () => {
    const plain = HTMLCanvasElement.prototype.getContext;
    const squares: number[][] = [];
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement) {
      const ctx = plain.call(this, "2d") as unknown as Record<string, unknown>;
      ctx["strokeRect"] = (...at: number[]) => ctx["strokeStyle"] === "#f2c94c" && squares.push(at);
      return ctx;
    } as unknown as typeof HTMLCanvasElement.prototype.getContext;
    const { replay } = mount();
    replay.applyMap(read("cockpit", "arena_map.json"));
    const picture = (seq: number, objective: unknown): void => {
      replay.applyObserver(
        { match: 7, now_ms: seq * 1_000, cell_cm: 1_000, width: 96, height: 64, objective, units: [["RA", "R", 6, 4, 90, 301, "pm"]] },
        seq,
        0,
      );
    };
    picture(1, null);
    replay.applyMap(read("cockpit", "arena_map.json"));
    await tick();
    expect(document.querySelector("canvas")).not.toBeNull();
    expect(squares).toEqual([]);
    picture(2, { cell: [10, 8], letter: "B", radius_cells: 2 });
    await tick();
    const canvas = document.querySelector("canvas")!;
    const win = composeReplayWindow(replay.map!, replay.doc!, frameAt(replay.doc!, 2_000), 0, COCKPIT_VIEW_CELLS, COCKPIT_VIEW_CELLS);
    const px = canvas.width / win.w;
    expect([win.x0, win.y0]).toEqual([0, 0]);
    expect(squares.at(-1)).toEqual([8 * px, (win.h - 11) * px, 5 * px, 5 * px]);
  });

  it("Wave GA: exposes aria-pressed states across replay camera, HD, play/pause, team/shot filter, and unit focus controls", async () => {
    await opened();

    const overviewBtn = screen.getByRole("button", { name: "overview" });
    const tacticalBtn = screen.getByRole("button", { name: "tactical" });
    const playBtn = screen.getByRole("button", { name: "play" });
    const allUnitsBtn = screen.getByRole("button", { name: "Filter all units" });
    const redUnitsBtn = screen.getByRole("button", { name: "Filter red units" });
    const allShotsBtn = screen.getByRole("button", { name: "Filter all shots" });
    const hitsShotsBtn = screen.getByRole("button", { name: "Filter hits shots" });

    expect(overviewBtn.getAttribute("aria-pressed")).toBe("true");
    expect(tacticalBtn.getAttribute("aria-pressed")).toBe("false");
    expect(playBtn.getAttribute("aria-pressed")).toBe("false");
    expect(allUnitsBtn.getAttribute("aria-pressed")).toBe("true");
    expect(redUnitsBtn.getAttribute("aria-pressed")).toBe("false");
    expect(allShotsBtn.getAttribute("aria-pressed")).toBe("true");
    expect(hitsShotsBtn.getAttribute("aria-pressed")).toBe("false");

    await fireEvent.click(tacticalBtn);
    await fireEvent.click(redUnitsBtn);
    await fireEvent.click(hitsShotsBtn);
    await tick();
    expect(tacticalBtn.getAttribute("aria-pressed")).toBe("true");
    expect(overviewBtn.getAttribute("aria-pressed")).toBe("false");
    expect(redUnitsBtn.getAttribute("aria-pressed")).toBe("true");
    expect(hitsShotsBtn.getAttribute("aria-pressed")).toBe("true");
    const hdBtn = screen.getByRole("button", { name: /^(640p|1280p)$/ });
    expect(hdBtn.getAttribute("aria-pressed")).toMatch(/^(true|false)$/);
    const focusedUnitBtn = document.querySelector("button.unit.focus");
    expect(focusedUnitBtn?.getAttribute("aria-pressed")).toBe("true");
  });

  it("Wave GH: Live Observer exposes Keys ? toggle and live observer shortcut legend", async () => {
    const { replay } = mount();
    replay.applyObserver(
      {
        schema: { id: "arena.observer", version: 1, retain: "latest" },
        match: 7,
        now_ms: 90_000,
        tempo: "engaged",
        floor_ms: null,
        in_flight: 1,
        units: [
          ["R1", "R", 6, 4, 90, 301, "p"],
          ["B1", "B", 20, 14, 270, 302, "p"],
        ],
      },
      5,
      0,
    );
    replay.applyMap(read("cockpit", "arena_map.json"));
    await tick();

    const keysBtn = screen.getByRole("button", { name: "Keys ?" });
    expect(keysBtn.getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByLabelText("live observer keyboard shortcuts")).toBeNull();

    await fireEvent.click(keysBtn);
    await tick();
    expect(keysBtn.getAttribute("aria-expanded")).toBe("true");
    const strip = screen.getByLabelText("live observer keyboard shortcuts");
    expect(strip.textContent).toContain("Camera");
    expect(strip.textContent).toContain("Next Unit");
    expect(strip.textContent).not.toContain("1–6");
  });

  it("Wave GP & Review B-36: leaves 1-6 to shell screen switching, yields Tab/Space to focused buttons, and keeps Shift+Arrows and </> speed hotkeys", async () => {
    const { replay } = await opened();
    expect(replay.focus).toBe(0);

    // Review B-36: Digits 1-6 must NOT be captured by ReplayScreen so shell screen switching stays intact
    const ev2 = new KeyboardEvent("keydown", { key: "2", cancelable: true, bubbles: true });
    window.dispatchEvent(ev2);
    await tick();
    expect(ev2.defaultPrevented).toBe(false);
    expect(replay.focus).toBe(0);

    // Review B-36: Focused buttons retain Tab and Space without replay hijacking them
    const keysBtn = screen.getByRole("button", { name: "Keys ?" });
    keysBtn.focus();
    const evTab = new KeyboardEvent("keydown", { key: "Tab", cancelable: true, bubbles: true });
    keysBtn.dispatchEvent(evTab);
    await tick();
    expect(evTab.defaultPrevented).toBe(false);
    expect(replay.focus).toBe(0);

    const wasPlaying = replay.playing;
    const evSpace = new KeyboardEvent("keydown", { key: " ", cancelable: true, bubbles: true });
    keysBtn.dispatchEvent(evSpace);
    await tick();
    expect(evSpace.defaultPrevented).toBe(false);
    expect(replay.playing).toBe(wasPlaying);
    keysBtn.blur();

    // Shift+ArrowRight scrubs +1000ms (fine) vs ArrowRight +5000ms
    replay.seek(0);
    await tick();
    await fireEvent.keyDown(window, { key: "ArrowRight", shiftKey: true });
    await tick();
    expect(replay.cursorMs).toBe(1000);

    // ">" steps speed from 1x -> 2x, "<" steps back to 1x
    const speedBtn = screen.getByRole("button", { name: "playback speed" });
    expect(speedBtn.textContent).toBe("1x");
    await fireEvent.keyDown(window, { key: ">" });
    await tick();
    expect(speedBtn.textContent).toBe("2x");
    await fireEvent.keyDown(window, { key: "<" });
    await tick();
    expect(speedBtn.textContent).toBe("1x");

    // Keys ? legend documents Speed and does not claim shell digits 1-6
    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    const strip = screen.getByLabelText("replay keyboard shortcuts").textContent ?? "";
    expect(strip).not.toContain("1–6");
    expect(strip).toContain("Speed");
  });

  it("Wave GU: clicking shot/wreck rows focuses shooter/wrecked unit and clicking 2D overview map focuses unit dot", async () => {
    const { replay } = await opened();
    replay.seek(9000);
    replay.focus = 0;
    await tick();

    // 1. Clicking a shot row by BA (roster index 2 in replay_doc.json? check by button text) seeks AND focuses shooter
    const baShotBtn = screen.getByRole("button", { name: /0:08\s+BA at RA: miss/ });
    await fireEvent.click(baShotBtn);
    await tick();
    expect(replay.cursorMs).toBe(8000);
    expect(replay.doc?.roster[replay.focus]?.callsign).toBe("BA");

    // 2. Clicking a wreck row for BB seeks AND focuses BB
    replay.seek(9000);
    await tick();
    const bbWreckBtn = screen.getByRole("button", { name: /0:07\s+BB wrecked/ });
    await fireEvent.click(bbWreckBtn);
    await tick();
    expect(replay.cursorMs).toBe(7000);
    expect(replay.doc?.roster[replay.focus]?.callsign).toBe("BB");

    // 3. Clicking directly on RA's marker on the 2D overview canvas focuses RA
    const canvas = screen.getByLabelText("replay window") as HTMLCanvasElement;
    vi.spyOn(canvas, "getBoundingClientRect").mockReturnValue({
      left: 0,
      top: 0,
      width: canvas.width,
      height: canvas.height,
      right: canvas.width,
      bottom: canvas.height,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    });
    const doc = replay.doc!;
    const frame = replay.doc ? frameAt(doc, replay.cursorMs) : null;
    expect(frame).not.toBeNull();
    // Click near center of canvas where focused unit isn't RA? Better: compute exact RA marker coords via composeReplayWindow
    const map = replay.map!;
    const win = composeReplayWindow(map, doc, frame!, replay.focus, COCKPIT_VIEW_CELLS, COCKPIT_VIEW_CELLS);
    const raMarker = win.markers.find((m) => m.designator === "RA");
    expect(raMarker).toBeDefined();
    const px = canvas.width / win.w;
    const clickX = raMarker!.x * px + px / 2;
    const clickY = (win.h - 1 - raMarker!.y) * px + px / 2;
    await fireEvent.click(canvas, { clientX: clickX, clientY: clickY });
    await tick();
    expect(replay.doc?.roster[replay.focus]?.callsign).toBe("RA");
  });

  it("Wave HG: Home/End keys pause and seek bounds, timeline pin pauses and highlights active step, and filtered empty messages stay accurate", async () => {
    const { replay } = await opened();
    const endMs = replay.doc!.end_ms;
    replay.playing = true;
    await tick();

    // 1. Shift+R / End pauses playback and jumps to end_ms; 0 / Home pauses and jumps to 0
    await fireEvent.keyDown(window, { key: "R", shiftKey: true });
    await tick();
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(endMs);

    replay.playing = true;
    await fireEvent.keyDown(window, { key: "0" });
    await tick();
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(0);

    replay.playing = true;
    await fireEvent.keyDown(window, { key: "End" });
    await tick();
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(endMs);

    replay.playing = true;
    await fireEvent.keyDown(window, { key: "Home" });
    await tick();
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(0);

    // 2. Clicking timeline pin pauses playback and marks that pin active (aria-current="step")
    replay.playing = true;
    const hitPin = screen.getByRole("button", { name: "Jump to RA hit BA" });
    await fireEvent.click(hitPin);
    await tick();
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(6000);
    expect(hitPin.classList.contains("active")).toBe(true);
    expect(hitPin.getAttribute("aria-current")).toBe("step");

    // 3. Filter-accurate empty shot messages at t=0
    replay.seek(0);
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Filter hits shots" }));
    await tick();
    expect(screen.getByLabelText("shots").textContent).toContain("No hits yet.");

    await fireEvent.click(screen.getByRole("button", { name: "Filter focus shots" }));
    await tick();
    expect(screen.getByLabelText("shots").textContent).toContain("No shots for focused unit yet.");
  });

  it("Wave HR: disables transport on zero-duration tape, disables empty team filter, disables followed Top Gun, and disables default 100% zoom reset", async () => {
    const { replay } = await opened();

    // 1. Iso 2.5D zoom reset disables at default 100% and enables once zoomed
    await fireEvent.click(screen.getByRole("button", { name: "tactical" }));
    await tick();
    const resetZoomBtn = screen.getByRole("button", { name: "reset zoom" }) as HTMLButtonElement;
    expect(resetZoomBtn.disabled).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "zoom in" }));
    await tick();
    expect(resetZoomBtn.disabled).toBe(false);
    await fireEvent.click(resetZoomBtn);
    await tick();
    expect(resetZoomBtn.disabled).toBe(true);

    // 2. Top Gun disables once already focused on the MVP
    replay.seek(replay.doc!.end_ms);
    replay.focus = 1;
    await tick();
    const topGunBtn = screen.getByRole("button", { name: "focus top gun unit" }) as HTMLButtonElement;
    expect(topGunBtn.disabled).toBe(false);
    await fireEvent.click(topGunBtn);
    await tick();
    expect(topGunBtn.disabled).toBe(true);

    // 3. Zero-duration single-side replay disables play, speed, scrubber, and empty Blue team filter
    const rawDoc = read("replay", "replay.json");
    replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 0,
      roster: [{ callsign: "RA", team: "red" }],
      keyframes: [[0, [[10, 10, 90]]]],
      shots: [],
      destroyed: [],
    });
    await tick();
    expect((screen.getByRole("button", { name: "play" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "playback speed" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByLabelText("arena time") as HTMLInputElement).disabled).toBe(true);
    await fireEvent.keyDown(window, { key: " " });
    await tick();
    expect(replay.playing).toBe(false);
    expect((screen.getByRole("button", { name: "Filter red units" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Filter blue units" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave IG: zero-duration replay skips timeline transport hotkeys without preventing default", async () => {
    const { replay } = await opened();
    const rawDoc = read("replay", "replay.json");
    replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 0,
      roster: [{ callsign: "RA", team: "red" }],
      keyframes: [[0, [[10, 10, 90]]]],
      shots: [],
      destroyed: [],
    });
    await tick();

    for (const key of [" ", "r", "0", "Home", "End", "ArrowLeft", "ArrowRight", "[", "]", "w", "W"]) {
      const ev = new KeyboardEvent("keydown", { key, cancelable: true });
      window.dispatchEvent(ev);
      expect(ev.defaultPrevented).toBe(false);
    }
    expect(replay.playing).toBe(false);
    expect(replay.cursorMs).toBe(0);
  });

  it("Wave IV: replay suppresses hotkeys when a modal dialog is open and supports uppercase V camera cycling", async () => {
    const { replay } = await opened();
    const rawDoc = read("replay", "replay.json");
    replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
    });
    await tick();

    // Open dialog blocks replay transport & camera hotkeys
    const dialog = document.createElement("div");
    dialog.setAttribute("role", "dialog");
    document.body.appendChild(dialog);
    try {
      const spaceEv = new KeyboardEvent("keydown", { key: " ", cancelable: true });
      window.dispatchEvent(spaceEv);
      expect(spaceEv.defaultPrevented).toBe(false);
      expect(replay.playing).toBe(false);

      const vEv = new KeyboardEvent("keydown", { key: "V", cancelable: true });
      window.dispatchEvent(vEv);
      expect(vEv.defaultPrevented).toBe(false);
      expect(screen.getByRole("button", { name: "overview" }).getAttribute("aria-pressed")).toBe("true");
    } finally {
      dialog.remove();
    }

    // Without dialog, uppercase V cycles camera cleanly from overview -> iso25d
    const vActive = new KeyboardEvent("keydown", { key: "V", cancelable: true });
    window.dispatchEvent(vActive);
    await tick();
    expect(vActive.defaultPrevented).toBe(true);
    expect(screen.getByRole("button", { name: "tactical" }).getAttribute("aria-pressed")).toBe("true");
  });

  it("Wave JB: excludes neutral observer units from Blue tally, ignores waiting-state hotkeys, and disables highlight/wreck jumps on zero-duration replays", async () => {
    // 1. Waiting state (doc === null) ignores hotkeys cleanly without preventing default
    const waiting = mount();
    const waitV = new KeyboardEvent("keydown", { key: "v", cancelable: true });
    window.dispatchEvent(waitV);
    expect(waitV.defaultPrevented).toBe(false);

    // 2. Live observer excludes wrecked units and non-red/blue neutral entries from Blue alive tally
    waiting.replay.applyObserver(
      {
        schema: { id: "arena.observer", version: 1, retain: "latest" },
        match: 12,
        now_ms: 45_000,
        tempo: "engaged",
        floor_ms: null,
        in_flight: 0,
        units: [
          ["R1", "R", 6, 4, 90, 401, "p"],
          ["B1", "B", 20, 14, 270, 402, "p"],
          ["B2", "B", 18, 12, 270, 404, "pw"],
        ],
      },
      5,
      0,
    );
    waiting.replay.observer = {
      ...waiting.replay.observer!,
      units: [
        ...waiting.replay.observer!.units,
        {
          callsign: "N1",
          team: "neutral" as unknown as "red",
          cell: [12, 10],
          heading_deg: 0,
          id: 403,
          flags: "p",
        },
      ],
    };
    waiting.replay.applyMap(read("cockpit", "arena_map.json"));
    await tick();
    expect(screen.getByLabelText("live observer team tally").textContent).toContain("Red 1 vs Blue 1");
    expect(screen.getByLabelText("live observer team tally").textContent).toContain("Tied");

    // 3. Zero-duration replay with stray events still disables prev/next highlight and wreck jump buttons
    waiting.replay.applyObserver({ watching: false }, 6, 0);
    waiting.replay.applyGrid(read("replay", "replay_window.json"), 7);
    const rawDoc = read("replay", "replay.json");
    waiting.replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 0,
      roster: [
        { callsign: "RA", team: "red" },
        { callsign: "BA", team: "blue" },
      ],
      keyframes: [[0, [[10, 10, 90], [18, 10, 270]]]],
      shots: [[500, 0, 1, "hit"]],
      destroyed: [[500, 1]],
    });
    await tick();
    expect((screen.getByRole("button", { name: "previous combat highlight" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "next combat highlight" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "previous wreck" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "next wreck" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("Wave JK: disabled zero-duration playback speed clears active and aria-pressed state", async () => {
    const { replay } = await opened();
    const speedBtn = screen.getByRole("button", { name: "playback speed" }) as HTMLButtonElement;
    await fireEvent.click(speedBtn);
    await tick();
    expect(speedBtn.textContent).toBe("2x");
    expect(speedBtn.classList.contains("active")).toBe(true);
    expect(speedBtn.getAttribute("aria-pressed")).toBe("true");

    const rawDoc = read("replay", "replay.json");
    replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 0,
      roster: [{ callsign: "RA", team: "red" }],
      keyframes: [[0, [[10, 10, 90]]]],
      shots: [],
      destroyed: [],
    });
    await tick();
    expect(speedBtn.disabled).toBe(true);
    expect(speedBtn.classList.contains("active")).toBe(false);
    expect(speedBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave KD: pressing g focuses Top Gun unit in replay mode and Keys strip documents g Top Gun", async () => {
    const { replay } = await opened();
    const rawDoc = read("replay", "replay.json");
    replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 10_000,
      roster: [
        { callsign: "RA", team: "red" },
        { callsign: "RB", team: "red" },
        { callsign: "BA", team: "blue" },
      ],
      keyframes: [
        [0, [[10, 10, 90], [10, 14, 90], [20, 10, 270]]],
        [10_000, [[12, 10, 90], [12, 14, 90], [18, 10, 270]]],
      ],
      shots: [
        [2000, 1, 2, "hit"],
        [4000, 1, 2, "hit"],
      ],
      destroyed: [[4000, 2]],
      best_unit: 1,
    });
    replay.seek(10_000);
    replay.focus = 0;
    await tick();

    const gEv = new KeyboardEvent("keydown", { key: "g", cancelable: true });
    window.dispatchEvent(gEv);
    await tick();
    expect(gEv.defaultPrevented).toBe(true);
    expect(replay.focus).toBe(1);

    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    expect(screen.getByLabelText("replay keyboard shortcuts").textContent).toContain("Top Gun");
  });

  it("Wave KQ: Live Observer surfaces focused unit status badge and zero-duration replay hides pin track while keeping g Top Gun hotkey", async () => {
    const m = mount();
    m.replay.applyMap(read("cockpit", "arena_map.json"));
    m.replay.applyObserver(
      {
        watching: true,
        match: 91,
        arena: "proving_ground",
        now_ms: 18_000,
        tempo: "live",
        in_flight: 1,
        width: 32,
        height: 32,
        cell_cm: 1000,
        units: [
          ["R1", "R", 12, 12, 90, 301, "p"],
          ["R2", "R", 14, 12, 90, 302, "sm"],
          ["B1", "B", 24, 12, 270, 303, "m"],
          ["B2", "B", 26, 12, 270, 304, "wm"],
        ],
      },
      7,
      0,
    );
    await tick();

    expect(screen.getByLabelText("live observer focused unit").textContent).toContain(
      "Focus: R1 (#301 PILOT · ONLINE)",
    );
    m.replay.focus = 1;
    await tick();
    expect(screen.getByLabelText("live observer focused unit").textContent).toContain(
      "Focus: R2 (#302 AI · STARTING)",
    );
    m.replay.focus = 2;
    await tick();
    expect(screen.getByLabelText("live observer focused unit").textContent).toContain(
      "Focus: B1 (#303 AI · COLD)",
    );
    m.replay.focus = 3;
    await tick();
    expect(screen.getByLabelText("live observer focused unit").textContent).toContain(
      "Focus: B2 (#304 AI · WRECK)",
    );

    // Zero-duration replay hides degenerate pin-track while preserving g Top Gun focus shortcut
    m.replay.applyObserver({ watching: false }, 8, 0);
    m.replay.applyGrid(read("replay", "replay_window.json"), 9);
    const rawDoc = read("replay", "replay.json");
    m.replay.applyDocument({
      schema: { id: "arena.replay", version: 1, shape: "replay" },
      ...rawDoc,
      end_ms: 0,
      roster: [
        { callsign: "RA", team: "red" },
        { callsign: "RB", team: "red" },
        { callsign: "BA", team: "blue" },
      ],
      keyframes: [[0, [[10, 10, 90], [10, 14, 90], [20, 10, 270]]]],
      shots: [[0, 1, 2, "hit"]],
      destroyed: [[0, 2]],
      best_unit: 1,
    });
    m.replay.focus = 0;
    await tick();

    expect(screen.queryByLabelText("combat timeline markers")).toBeNull();
    const gEv = new KeyboardEvent("keydown", { key: "g", cancelable: true });
    window.dispatchEvent(gEv);
    await tick();
    expect(gEv.defaultPrevented).toBe(true);
    expect(m.replay.focus).toBe(1);
  });
});
