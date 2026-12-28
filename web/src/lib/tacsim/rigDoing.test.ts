/** What a rig does, in words and in real time, and which orders the server refuses meanwhile. */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { hearIcRate, icRate } from "./icRate.svelte";
import { busyWords, doingWords, doneOf, GameClock, isRefused, readDoing, rigOrdered, timeLeft, type RigDoing } from "./rigDoing";

const doing = (more: object, run?: object): RigDoing => readDoing({ doing: { kind: "scan", started_ic: 1_000, due_ic: 1_600, ...more }, run })!;

describe("what a rig does", () => {
  it("has the same words as the other clients", () => {
    const words = (kind: string): string => doingWords(doing({ kind }));
    expect(["launch", "drive", "scan", "sound", "mine", "recover", "unload", "dump", "tow"].map(words)).toEqual([
      "Going down the ramp", "Driving", "Scanning", "Sounding", "Mining", "Coming back to the bay", "Unloading into the hold", "Emptying the hopper", "tow",
    ]);
    const mine = { kind: "mine", k: 2, cycles: 4, ore: "carbon ore" };
    expect(doingWords(doing(mine))).toBe("Mining carbon ore, cycle 2 of 4");
    expect(doingWords(doing({ ...mine, k: 1, cycles: 1 }))).toBe("Mining carbon ore");
    expect(doingWords(doing(mine, { blind: true }))).toBe("Coring");
  });

  it("counts real time, and says that it finishes until the server says what is next", () => {
    const at = (due: number, now: number | null = 0): string => timeLeft(doing({ due_ic: due }), now);
    expect([at(24 * 70), at(24 * 5), at(24 * 3_599), at(24 * 3_900), at(24 * 70, null)]).toEqual(["1:10 left", "0:05 left", "59:59 left", "1 h 05 m left", ""]);
    expect([at(1_000, 1_000), at(1_000, 5_000)]).toEqual(["finishing", "finishing"]);
    expect(busyWords(doing({ kind: "mine", ore: "ice", due_ic: 24 * 70 }), 0)).toBe("Mining, 1:10");
    expect([500, 1_000, 1_300, 1_600, 9_000].map((now) => doneOf(doing({}), now))).toEqual([0, 0, 0.5, 1, 1]);
  });

  it("does not invent a time", () => {
    expect(readDoing({ doing: null })).toBeNull();
    expect(readDoing({ act: { kind: "scan", due_ic: 9 } })).toBeNull();
    expect(readDoing({ doing: { kind: "scan", due_ic: 9 } })).toBeNull();
  });
});

describe("an order for a busy rig", () => {
  const acts = ["launch go", "recover go", "dump", "unload", "mine go", "mine carbon 2", "scan go", "sound quiet go", "drive C117 go", "drive C117", "mine stop", "tow #4 go", "tow #4", "plan C117 go", "plan show", "posture hold"];
  const refused = (kind: string): string[] => acts.filter((act) => isRefused(`+tv/1 ${act}`, doing({ kind })));

  it("goes by the refusals of the server", () => {
    expect(refused("scan")).toEqual(["launch go", "recover go", "dump", "unload", "mine go", "mine carbon 2", "scan go", "sound quiet go", "drive C117 go", "drive C117", "tow #4 go"]);
    // A rig that drills also scans, sounds, looks at a way, and stops.
    expect(refused("mine")).toEqual(["launch go", "recover go", "dump", "unload", "mine go", "mine carbon 2", "drive C117 go", "tow #4 go"]);
    expect(isRefused("+tv/1/launch mind=filed:4", doing({}))).toBe(true);
  });

  it("knows which rig a line is for", () => {
    expect(["+tv/2 scan go", "+tv/1/launch", "+tv/bay out", "+tv", "+ship/plan ceres"].map(rigOrdered)).toEqual([2, 1, null, null, null]);
  });
});

describe("the clock of the game", () => {
  beforeEach(() => void vi.useFakeTimers({ now: 1_000_000, toFake: ["Date", "performance", "setInterval", "setTimeout"] }));
  afterEach(() => {
    vi.useRealTimers();
    hearIcRate(24);
  });

  it("runs on between two rooms, 24 seconds in each", () => {
    const clock = new GameClock();
    expect(clock.now).toBeNull();
    clock.read(5_000, 70_000);
    vi.advanceTimersByTime(10_000);
    expect(clock.now).toBeCloseTo(5_240);
  });

  it("is not set back by a frame that comes late or once more", () => {
    const clock = new GameClock();
    // The replay after a break: a room of ten minutes ago, and then a frame of now.
    clock.read(5_000, 70_000);
    clock.hear(670_000);
    expect(clock.now).toBeCloseTo(5_000 + 600 * 24);
    clock.hear(669_000);
    clock.read(100, 60_000);
    expect(clock.now).toBeCloseTo(5_000 + 600 * 24);
  });

  it("takes the rate from the server, and does not jump when it changes", () => {
    expect(icRate()).toBe(24);
    const clock = new GameClock();
    clock.readFrame({ now_ic: 5_000, ic_rate: 24 }, 70_000);
    vi.advanceTimersByTime(10_000);
    clock.readFrame({ now_ic: 5_240, ic_rate: 100 }, 80_000);
    expect(clock.now).toBeCloseTo(5_240);
    vi.advanceTimersByTime(1_000);
    expect(clock.now).toBeCloseTo(5_340);
    expect(timeLeft(doing({ due_ic: 5_340 + 700 }), clock.now)).toBe("0:07 left");
    // One of before that comes once more, and one that is no rate.
    clock.readFrame({ now_ic: 5_000, ic_rate: 24 }, 70_000);
    for (const none of [undefined, null, 0, -24, "24", Number.NaN]) clock.readFrame({ now_ic: 5_340, ic_rate: none }, 81_000);
    expect(icRate()).toBe(100);
  });

  it("is not earlier than the begin of what a rig does", () => {
    const clock = new GameClock();
    const begins = (ic: number, ts: number): void => clock.readFrame({ rig: { doing: { kind: "scan", started_ic: ic, due_ic: ic + 600 } } }, ts);
    // It may have begun long ago, so it does not say what time it is.
    begins(10, 70_000);
    expect(clock.now).toBeNull();
    clock.read(5_000, 70_000);
    begins(10, 70_000);
    expect(clock.now).toBeCloseTo(5_000);
    begins(216_000, 70_000);
    expect(clock.now).toBeCloseTo(216_000);
    // One of before that comes once more.
    begins(300_000, 60_000);
    expect(clock.now).toBeCloseTo(216_000);
    expect(icRate()).toBe(24);
  });

  it("follows a clock that staff let run ahead, and does not flicker", () => {
    const clock = new GameClock();
    let shown = 0;
    for (let half = 0; half < 40; half += 1) {
      // Two frames in each second of the server, which counts whole ones.
      clock.readFrame({ now_ic: 5_000 + Math.floor(half / 2) * 3_600, ic_rate: 24 }, 70_000 + half * 500);
      expect(clock.now).toBeGreaterThanOrEqual(5_000 + Math.floor(half / 2) * 3_600);
      expect(clock.now).toBeGreaterThan(shown);
      shown = clock.now!;
      vi.advanceTimersByTime(500);
    }
    // A clock that the server corrects is taken over.
    clock.readFrame({ now_ic: 9_000 }, 90_000);
    expect(clock.now).toBeCloseTo(9_000);
  });
});
