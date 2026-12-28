/** The rate that the server says, in everything that turns IC time into real time. */
import { afterEach, describe, expect, it } from "vitest";

import { seatTimes } from "./campaignFeeds";
import { leavingWords } from "./departure";
import { buildCoopDormancyAndReleaseGuard } from "./economy";
import { conditionTimes } from "./fieldDesk";
import { fleetCard } from "./foundryFeeds";
import { hearIcRate, icRate } from "./icRate.svelte";
import { nextOperationTime } from "./isidisOperation";
import { passageOfView } from "./passage";
import { busyWords, readDoing } from "./rigDoing";
import { rigTermTimes } from "./squadFeeds";
import { formatRealTransitDuration } from "./trade";
import { nextCharge } from "./tradeFeeds";
import { journeyCard } from "./travelFeeds";
import { nextDeskTime } from "./treasury";
import { secondsLeft } from "./voidOffer.svelte";
import { nextLegIn } from "./voyageLegs";

afterEach(() => hearIcRate(24));

const HOUR = 3_600;
/** An hour at 24, and half an hour at 48. */
const AT = 24 * HOUR;
const FRAME = { now_ic: 0, now_utc: 0 };
const rows = (row: object): object => ({ total: 1, truncated: false, rows: [row] });
const passage = (): ReturnType<typeof passageOfView> => {
  const frame = { passage: { to: { port_name: "Ceres" }, total_ic_secs: AT, can_depart: true } };
  return passageOfView({ state: "data", data: frame, frame, old: false, trouble: null });
};

/** The real seconds that each says. Some are asked for a minute after the time. */
const SECONDS: Readonly<Record<string, readonly [read: () => unknown, after?: number]>> = {
  "the offer of a seat": [() => seatTimes(rows({ state: "open", expires_ic: AT }), FRAME)[0]!.expiresUtc],
  "the extraction of a captive": [() => conditionTimes({ location: { extract_from_ic: AT } }, FRAME)[0]!.expiresUtc],
  "the window of Isidis": [() => nextOperationTime({ operation: { opens_ic: AT } }, FRAME), 60],
  "the term of a rig": [
    () => rigTermTimes(rows({ past_term: false, status: "active", term_ends_ic: AT, terms_due: 0 }), FRAME)[0]!.expiresUtc,
  ],
  "a charge": [() => nextCharge(rows({ due: { clock: "ic", at: AT } }), FRAME), 60],
  "a paper that lapses": [() => nextDeskTime(rows({ lapses_ic: AT }), FRAME), 60],
  "a deadline of a paper": [() => nextDeskTime(rows({ deadline: { clock: "ic", at: AT } }), FRAME), 60],
  "the offer of a void": [() => secondsLeft({ until_ic: AT }, FRAME)],
  "the leg of a passage": [() => nextLegIn(rows({ voyage: { legs: [{ due_ic: AT }] } }), FRAME), 60],
};

/** What each says at 24 and at 48. */
const WORDS: Readonly<Record<string, readonly [read: () => string, at24: string, at48: string]>> = {
  "a passage": [() => passage().time, "1.0 IC days, ~1h real", "1.0 IC days, ~30m real"],
  "the hour when she is there": [() => leavingWords(passage(), 0, false), "there about 01:00 UTC", "there about 00:30 UTC"],
  "a way on the chart": [() => formatRealTransitDuration(AT), "~1h real", "~30m real"],
  "a journey": [() => journeyCard({ kind: "road", held: null, next: null, arrival_ic: AT }, FRAME, 0).lines.join(" "), "Arrives in about 1h", "Arrives in about 30m"],
  "the next payment": [() => fleetCard({ payments: { next_ic: AT } }, FRAME).lines[0]!, "due in 1h", "due in 30m"],
  "a rig at work": [() => busyWords(readDoing({ doing: { kind: "scan", started_ic: 0, due_ic: AT } })!, 0), "Scanning, 1 h 00 m", "Scanning, 30:00"],
};

describe("the rate of the server", () => {
  it.each(Object.entries(SECONDS))("counts %s", (_, [read, after = 0]) => {
    expect(read()).toBe(HOUR + after);
    hearIcRate(48);
    expect(read()).toBe(HOUR / 2 + after);
  });

  it.each(Object.entries(WORDS))("tells %s", (_, [read, at24, at48]) => {
    expect(read()).toContain(at24);
    hearIcRate(48);
    expect(read()).toContain(at48);
  });

  it("counts the IC days of a charter that lies still", () => {
    const { dormancyRealDays, dormancyIcDays } = buildCoopDormancyAndReleaseGuard(null, null, null);
    expect(dormancyIcDays).toBe(dormancyRealDays * 24);
    hearIcRate(48);
    expect(buildCoopDormancyAndReleaseGuard(null, null, null).dormancyIcDays).toBe(dormancyRealDays * 48);
  });

  it("is 24 until the server says another", () => {
    expect(icRate()).toBe(24);
  });
});
