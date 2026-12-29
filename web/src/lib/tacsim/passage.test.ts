// Choosing a passage (doc 53 unit CL.34). The same file of cases and words is read by `TacSimPassageTests.cs` and by the
// terminal's `passage/tests.rs`.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import places from "../fixtures/places.json";
import { LATENCY_MS, RecordedServer, sample } from "../fixtures/recordedServer";
import { GATHER_MS, PASSAGE_FEED, WHOLE, type SectionView } from "../stores/portFeeds.svelte";
import { arrivalWords, LATER_ARRIVALS, savesWords, spanName } from "./arrivals";
import { leavingWords, voyageOf } from "./departure";
import { destinationsIn, destinationsOf, leavesFrom, nextPort, passageFor, passageOfView, passageShown, showPassages } from "./passage";

type Row = Record<string, unknown>;
interface Case { name: string; sample: string; set?: Row; drop?: string[]; says: Row; now_utc?: number; has_hour?: boolean; at_once?: boolean; leaves?: string; own_says?: Row; own_leaves?: string }
interface Choice { name: string; sample: string; set?: Row; now_utc: number; rows: string[]; own_rows: string[]; saves: [number | null, string][] }
interface Line { line: string; to: string; arrive: string | null; fuel: number | null; has_hour: boolean; filed: boolean }
const words = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/passage.json"), "utf8")) as {
  zone_minutes: number; cases: Case[]; choices: Choice[]; voyages: Line[]; later_arrivals: [string, string][]; spans: [string, string][];
};
const { cases } = words;

/** The player is at the zone of the file. */
const inTheirZone = () => vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(-words.zone_minutes);
afterEach(() => void vi.restoreAllMocks());

function sampled(file: string, set: Row = {}, drop: readonly string[] = []): SectionView {
  const frame = sample(`${file}.json`);
  const at = (pointer: string): [Row, string] => {
    const keys = pointer.split("/").slice(1);
    const last = keys.pop()!;
    return [keys.reduce((node, key) => node[key] as Row, frame as Row), last];
  };
  for (const [pointer, value] of Object.entries(set)) at(pointer)[0][at(pointer)[1]] = value;
  for (const pointer of drop) delete at(pointer)[0][at(pointer)[1]];
  return { state: "data", data: frame, frame, old: false, trouble: null };
}

describe("the words of a passage", () => {
  it.each(cases)("$name", ({ sample: file, set, drop, says }) => {
    const it = passageOfView(sampled(file, set, drop));
    const { tag, supplies, time, reason, advice } = it;
    expect({ tag, supplies, time, reason, advice, short: [it.tankShortT, it.storesShortDays] }).toEqual(says);
  });

  it.each(cases.filter((it) => it.leaves !== undefined))("before she leaves: $name", ({ sample: file, set, drop, now_utc, has_hour, at_once, leaves }) => {
    expect(leavingWords(passageOfView(sampled(file, set, drop)), now_utc!, has_hour!, at_once)).toBe(leaves);
  });

  it.each(cases)("in the player's own time: $name", ({ sample: file, set, drop, says, own_says, now_utc, has_hour, at_once, leaves, own_leaves }) => {
    inTheirZone();
    const it = passageOfView(sampled(file, set, drop));
    expect({ reason: it.reason, advice: it.advice }).toEqual({ reason: says["reason"], advice: says["advice"], ...own_says });
    if (leaves !== undefined) expect(leavingWords(it, now_utc!, has_hour!, at_once)).toBe(own_leaves ?? leaves);
  });

  it.each(words.choices)("the arrivals to choose from: $name", ({ sample: file, set, now_utc, rows, own_rows, saves }) => {
    const it = passageOfView(sampled(file, set));
    const said = () => it.arrivals.map((row) => arrivalWords(row, now_utc));
    expect(said()).toEqual(rows);
    for (const [from, line] of saves) expect(savesWords(it.arrivals, from === null ? it : it.arrivals[from]!)).toBe(line);
    inTheirZone();
    expect(said()).toEqual(own_rows);
  });

  it("names a span, and the arrivals of a voyage whose load nobody knows", () => {
    expect(LATER_ARRIVALS.map((arrive) => [arrive, spanName(arrive)])).toEqual(words.later_arrivals);
    for (const [arrive, name] of words.spans) expect(spanName(arrive)).toBe(name);
  });

  it.each(words.voyages)("asks for what is named: $line", ({ line, to, arrive, fuel, has_hour, filed }) => {
    const it = voyageOf(line)!;
    expect(it).toMatchObject({ to, hasHour: has_hour, filed });
    expect([it.arrive ?? null, it.fuel ?? null]).toEqual([arrive, fuel]);
    expect(passageShown(it)[2]).toEqual({ to, ...(arrive ? { arrive } : {}), ...(fuel ? { fuel } : {}) });
  });

  it("knows the voyage that a line begins", () => {
    const way = { to: "ceres", via: null, throttle: null, hasHour: false, filed: false };
    expect(voyageOf("+ship/undock ceres")).toEqual(way);
    expect(voyageOf(" +SHIP/LIFT Ceres via=kirkwood throttle=750")).toEqual({ ...way, via: "kirkwood", throttle: 750 });
    expect(voyageOf("+ship/order depart ceres at=daily 20:00")).toEqual({ ...way, filed: true, hasHour: true });
    for (const line of ["+ship/undock", "+ship/plan ceres", "+ship/order skip 2", "+ship/order depart", "+helm/autopilot ceres", ""]) expect(voyageOf(line)).toBeNull();
  });

  it("holds back the leg home from a mining site, as the server counts it", () => {
    const frame = sample("port_passage_site.json");
    const row = frame["passage"] as Row;
    const site = passageOfView(sampled("port_passage_site"));
    expect([site.tankNeededT, site.burnT]).toEqual([row["tank_needed_t"], row["burn_t"]]);
    expect(site.tankNeededT).toBeGreaterThan(site.burnT!);
  });

  it("says why there is none while nobody has answered", () => {
    expect(passageOfView({ state: "loading" })).toMatchObject({ tag: "[UNKNOWN]", reason: "The server was asked for the passage." });
    expect(passageOfView({ state: "no_answer" }).reason).toBe("The server did not answer.");
    expect(passageOfView({ state: "refused", text: "Not now." }).reason).toBe("Not now.");
  });

  it("takes the ports and the ways from the server", () => {
    const ports = destinationsIn(sample("port_passage.json"))!;
    expect(ports.map((port) => [port.venue, port.name, port.via.map((way) => way.label)])).toEqual([
      ["ceres", "Ceres Freeport", ["Kirkwood Depot"]],
      ["isidis", "Isidis Concession", []],
    ]);
    expect([nextPort(ports, " Isidis"), nextPort(ports, "stickney"), nextPort([], "ceres"), nextPort(null, "ceres")]).toEqual(["isidis", "ceres", null, null]);
  });
});

describe("what a place is", () => {
  it("comes with each port, and is null without a text", () => {
    const row = (about: unknown): Row => ({ venue: "luna", port_name: "Aitken Highport", about });
    const rows = [row(places.luna), row(null), row({ kind: "A port" }), { venue: "luna" }];
    expect(destinationsIn({ destinations: rows })!.map((port) => port.about)).toEqual([places.luna, null, null, null]);
  });
});

describe("asking for a passage", () => {
  let server: RecordedServer;
  const ANSWERED = GATHER_MS + LATENCY_MS;
  const asked = (): Row[] => server.asked.filter((ask) => ask.feed === PASSAGE_FEED).map((ask) => ask.params);
  beforeEach(() => {
    vi.useFakeTimers();
    server = new RecordedServer();
  });
  afterEach(() => vi.useRealTimers());

  it("asks once for a port that two cards show, and names no sections", () => {
    showPassages(server.app.portFeeds, ["ceres", null]);
    showPassages(server.app.portFeeds, ["Ceres"]);
    server.app.portFeeds.show(...passageShown());
    vi.advanceTimersByTime(ANSWERED);
    expect(asked()).toEqual([{ to: "ceres" }, {}]);
    expect(passageFor(server.app.portFeeds, { to: "ceres" }).tankNeededT).toBe((sample("port_passage.json")["passage"] as { tank_needed_t: number }).tank_needed_t);
    expect(leavesFrom(server.app.portFeeds)).toBe("stickney");
    expect(destinationsOf(server.app.portFeeds)).toHaveLength(2);
    vi.advanceTimersByTime(600_000);
    expect(asked()).toHaveLength(2);
  });

  it("asks again when the ship, her hold or the money has changed, and for nothing else", () => {
    const close = showPassages(server.app.portFeeds, ["ceres"]);
    vi.advanceTimersByTime(ANSWERED);
    for (const [changed, times] of [["port.trade/ship", 2], ["port.finance/credit", 2], ["port.fleet/hulls", 3], ["port.trade/balance", 4]] as const) {
      server.change(changed);
      vi.advanceTimersByTime(ANSWERED);
      expect(asked(), changed).toHaveLength(times);
    }
    close();
    server.change("port.trade/ship");
    vi.advanceTimersByTime(ANSWERED);
    expect(asked()).toHaveLength(4);
  });

  it("waits as long as the server says when it asks too often, and keeps what it holds", () => {
    showPassages(server.app.portFeeds, ["ceres"]);
    vi.advanceTimersByTime(ANSWERED);
    const held = server.frames[PASSAGE_FEED]!;
    server.frames[PASSAGE_FEED] = { ...held, passage: null, refused_text: "You ask too often.", ask_again_utc: Number(held["now_utc"]) + 3 };
    server.change("port.trade/ship");
    vi.advanceTimersByTime(ANSWERED);
    expect(asked()).toHaveLength(2);
    expect(passageFor(server.app.portFeeds, { to: "ceres" }).tag).toBe("[READY TO LEAVE]");
    expect(server.app.portFeeds.view(PASSAGE_FEED, WHOLE, { to: "ceres" })).toMatchObject({ old: true });
    server.frames[PASSAGE_FEED] = { ...held, passage: { ...(held["passage"] as Row), tank_short_t: 9, can_depart: false } };
    vi.advanceTimersByTime(2_500);
    expect(asked()).toHaveLength(2);
    vi.advanceTimersByTime(1_000);
    expect(asked()).toHaveLength(3);
    expect(passageFor(server.app.portFeeds, { to: "ceres" }).tag).toBe("[FUEL SHORT]");
  });

  const view = () => server.app.portFeeds.view(PASSAGE_FEED, WHOLE, { to: "ceres" });
  /** The server says to wait for so long, and the function takes that back. */
  function toldToWait(secs: number): () => void {
    const held = server.frames[PASSAGE_FEED]!;
    server.frames[PASSAGE_FEED] = { ...held, passage: null, refused_text: "You ask too often.", ask_again_utc: Number(held["now_utc"]) + secs };
    return () => void (server.frames[PASSAGE_FEED] = held);
  }

  // The three clients have this story and the next two.
  it("shows an older answer after a newer request was told to wait, and says that it is old", () => {
    server.latencyMs = 4 * GATHER_MS;
    showPassages(server.app.portFeeds, ["ceres"]);
    vi.advanceTimersByTime(GATHER_MS);
    server.latencyMs = LATENCY_MS;
    const letAgain = toldToWait(5);
    server.change("port.trade/ship");
    vi.advanceTimersByTime(ANSWERED);
    expect(passageFor(server.app.portFeeds, { to: "ceres" }).reason).toBe("You ask too often.");
    vi.advanceTimersByTime(4 * GATHER_MS);
    expect(passageFor(server.app.portFeeds, { to: "ceres" }).tag).toBe("[READY TO LEAVE]");
    expect(view()).toMatchObject({ old: true, trouble: null });
    // It has the number of the newer request still, so a hint for something else asks nothing.
    server.change("port.finance/credit");
    vi.advanceTimersByTime(ANSWERED);
    expect(asked()).toHaveLength(2);
    letAgain();
    vi.advanceTimersByTime(5_000);
    expect(asked()).toHaveLength(3);
    expect(view()).toMatchObject({ old: false, trouble: null });
  });

  it("takes no word to wait for a trouble, and none at all after a newer request", () => {
    showPassages(server.app.portFeeds, ["ceres"]);
    vi.advanceTimersByTime(ANSWERED);
    const ask = () => server.app.portFeeds.refresh(PASSAGE_FEED, [WHOLE]);
    server.refusal = "Not now.";
    ask();
    vi.advanceTimersByTime(ANSWERED);
    const trouble = { state: "refused", text: "Not now." };
    expect(view()).toMatchObject({ old: true, trouble });
    server.refusal = null;
    let letAgain = toldToWait(600);
    ask();
    vi.advanceTimersByTime(ANSWERED);
    expect(view()).toMatchObject({ old: true, trouble: null });
    letAgain();
    for (const refusal of ["Not now.", null]) {
      server.refusal = null;
      letAgain = toldToWait(1);
      server.latencyMs = 4 * GATHER_MS;
      ask();
      vi.advanceTimersByTime(GATHER_MS);
      letAgain();
      server.latencyMs = LATENCY_MS;
      server.refusal = refusal;
      ask();
      for (const wait of [ANSWERED, 4 * GATHER_MS]) {
        vi.advanceTimersByTime(wait);
        expect(view()).toMatchObject(refusal === null ? { old: false, trouble: null } : { old: true, trouble });
      }
    }
    vi.advanceTimersByTime(60_000);
    expect(asked()).toHaveLength(7);
  });

  it("compares a passage from before the first hint by the start that it tells", () => {
    showPassages(server.app.portFeeds, ["ceres"]);
    vi.advanceTimersByTime(ANSWERED);
    // The server was restarted, and the numbers agree.
    server.startedUtc += 60;
    for (const old of [true, false]) {
      server.change();
      expect(view()).toMatchObject({ old });
      vi.advanceTimersByTime(ANSWERED);
      expect(asked()).toHaveLength(2);
    }
  });
});
