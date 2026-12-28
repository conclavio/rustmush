// When a ship is to be there (doc 54 unit DP.2): the choices of `port.passage`, and what a later arrival saves. The
// twins are Unity's and the terminal's, and `fixtures/passage.json` has the same words for all three.

import { asRow, listOf, numberIn, type Row } from "./worldFeeds";
import { icRate } from "./icRate.svelte";
import { ownClock, ownDay, ownHourAsUtc } from "./ownTime";

/** One arrival that a captain can choose, for the weight that she leaves with. */
export interface Arrival {
  /** What `arrive=` takes, or null for the soonest. */
  arrive: string | null;
  /** The soonest one on what is aboard, or on a full tank where the soonest of all takes more than that. */
  fits: boolean;
  icSecs: number;
  burnT: number;
  crewDays: number;
  tankShortT: number;
  storesShortDays: number;
}

/** The arrivals that can be named for a voyage whose load nobody knows yet. */
export const LATER_ARRIVALS = ["+4h", "+6h", "+8h", "+10h"];

export function arrivalsIn(passage: Row): Arrival[] {
  return (listOf(passage["arrivals"]) ?? []).map(asRow).flatMap((row) => {
    const [icSecs, burnT, crewDays] = [numberIn(row["total_ic_secs"]), numberIn(row["burn_t"]), numberIn(row["crew_days"])];
    if (icSecs === null || burnT === null || crewDays === null) return [];
    return [{
      arrive: typeof row["arrive"] === "string" ? row["arrive"] : null,
      fits: row["fits"] === true,
      icSecs,
      burnT,
      crewDays,
      tankShortT: numberIn(row["tank_short_t"]) ?? 0,
      storesShortDays: numberIn(row["stores_short_crew_days"]) ?? 0,
    }];
  });
}

/** `8 h` for `+8h`, `1 h 30 min` for `+90m`, and `Soonest` for null. */
export function spanName(arrive: string | null): string {
  const [, count, unit] = /^\+(\d+)([hm])$/.exec(arrive ?? "") ?? [];
  if (!count) return "Soonest";
  const minutes = Number(count) * (unit === "h" ? 60 : 1);
  const [hours, rest] = [Math.floor(minutes / 60), minutes % 60];
  return [...(hours > 0 ? [`${hours} h`] : []), ...(rest > 0 ? [`${rest} min`] : [])].join(" ");
}

/** What the player picked: "" for the soonest, `fits`, `hour` with an hour of their own time, or a span such as `+8h`. */
export interface ArrivalDraft {
  pick: string;
  typed: string;
}

export const SOONEST: ArrivalDraft = { pick: "", typed: "" };

/** The row that was picked. The soonest without one, also when the pick is a row no more. */
export const pickedRow = (rows: readonly Arrival[], { pick }: ArrivalDraft): Arrival | undefined =>
  rows.find((it) => (pick === "fits" ? it.fits : !it.fits && it.arrive === (pick || null))) ?? rows.find((it) => it.arrive === null);

/** What `arrive=` gets, or null for the soonest arrival. Without `rows` the pick is a span. */
export function arriveOf(draft: ArrivalDraft, rows: readonly Arrival[] | null, nowUtc: number): string | null {
  if (draft.pick === "hour") return ownHourAsUtc(draft.typed, nowUtc);
  return rows === null ? draft.pick || null : (pickedRow(rows, draft)?.arrive ?? null);
}

/** What the row that fits is on. */
const onWhat = (it: Arrival): string => (it.tankShortT > 0 ? "On a full tank" : "On the fuel aboard");

/** What is still to be bought, such as `17 t and 3 d short`, or "". */
const shortOf = (it: Arrival): string => {
  const short = [...(it.tankShortT > 0 ? [`${it.tankShortT} t`] : []), ...(it.storesShortDays > 0 ? [`${it.storesShortDays} d`] : [])];
  return short.length > 0 ? `${short.join(" and ")} short` : "";
};

/** `8 h: 31 t, 8 d, there 07:10 (14:10 UTC)`, and what is short for it. */
export function arrivalWords(it: Arrival, nowUtc: number): string {
  const there = Math.floor(nowUtc + it.icSecs / icRate());
  const day = ownDay(there, nowUtc);
  return [
    `${it.fits ? onWhat(it) : spanName(it.arrive)}: ${it.burnT} t`,
    `${it.crewDays} d`,
    `there ${ownClock(there)}${day === "today" ? "" : ` ${day}`}`,
    ...(shortOf(it) ? [shortOf(it)] : []),
  ].join(", ");
}

/** What is enough for her when she is short of something: the row that fits. `nowUtc` is the hour of the answer. */
export function fitsWords(it: Arrival, nowUtc: number): string {
  const there = Math.floor(nowUtc + it.icSecs / icRate());
  return `${onWhat(it)} she is there about ${ownClock(there)} ${ownDay(there, nowUtc)}: ${it.burnT} t of fuel and ${it.crewDays} d of provisions.`;
}

const HOURS = ["No", "One hour", "Two hours", "Three hours", "Four hours"];

/** `Two hours more saves 42 t of fuel.`: the first choice an hour or more after this passage, or "" when it saves nothing. */
export function savesWords(rows: readonly Arrival[], from: { icSecs: number | null; burnT: number | null }): string {
  const { icSecs, burnT } = from;
  if (icSecs === null || burnT === null) return "";
  const minutes = (it: Arrival): number => Math.round((it.icSecs - icSecs) / icRate() / 60);
  const later = rows.find((it) => !it.fits && minutes(it) >= 60);
  if (!later || later.burnT >= burnT) return "";
  const hours = Math.round(minutes(later) / 60);
  const words = HOURS[hours] ?? `${hours} hours`;
  return `${minutes(later) === hours * 60 ? words : `About ${words.toLowerCase()}`} more saves ${burnT - later.burnT} t of fuel.`;
}
