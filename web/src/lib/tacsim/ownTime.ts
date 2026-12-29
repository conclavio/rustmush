// Every hour in the player's own time with UTC in brackets (doc 54 unit DP.2). The server knows no player's zone, so
// all its hours are UTC, also those in its lines. The twin is Unity's, and `fixtures/passage.json` has the same words
// for both. The terminal is drawn on the server, so it stays in UTC.

const DAY_SECS = 86_400;

const zoneSecs = (utc: number): number => -new Date(utc * 1_000).getTimezoneOffset() * 60;
const iso = (secs: number): string => new Date(secs * 1_000).toISOString();
const dayOf = (utc: number): number => Math.floor((utc + zoneSecs(utc)) / DAY_SECS);

/** `07:30 (14:30 UTC)`, or `14:30 UTC` for a player whose own time that is. */
export function ownClock(utc: number): string {
  const zone = zoneSecs(utc);
  const hour = `${iso(utc).slice(11, 16)} UTC`;
  return zone === 0 ? hour : `${iso(utc + zone).slice(11, 16)} (${hour})`;
}

/** `today`, `tomorrow` or `in 2 days`, as the player's own calendar has it. */
export function ownDay(utc: number, nowUtc: number): string {
  const days = dayOf(utc) - dayOf(nowUtc);
  return days <= 0 ? "today" : days === 1 ? "tomorrow" : `in ${days} days`;
}

/** A line of the server with its hours said anew. It was written at `nowUtc`. */
export function inOwnTime(line: string, nowUtc: number): string {
  const today = Math.floor(nowUtc / DAY_SECS) * DAY_SECS;
  return line.replace(/(\d\d):(\d\d) UTC(?: (today|tomorrow|on (\d{4}-\d\d-\d\d)))?/g, (_all, hh, mm, day, date) => {
    const midnight = date ? Date.parse(date) / 1_000 : day === "tomorrow" ? today + DAY_SECS : today;
    const at = midnight + Number(hh) * 3_600 + Number(mm) * 60;
    if (!day) return ownClock(at);
    const days = dayOf(at) - dayOf(nowUtc);
    const word = days === 0 ? "today" : days === 1 ? "tomorrow" : `on ${iso(at + zoneSecs(at)).slice(0, 10)}`;
    return `${ownClock(at)} ${word}`;
  });
}

/** An hour that the player typed in their own time, such as `07:10`, as `arrive=` takes it, or null when it is none. */
export function ownHourAsUtc(typed: string, nowUtc: number): string | null {
  const [, hh, mm] = /^([01]?\d|2[0-3]):([0-5]\d)$/.exec(typed.trim()) ?? [];
  if (hh === undefined || mm === undefined) return null;
  return iso(DAY_SECS + Number(hh) * 3_600 + Number(mm) * 60 - zoneSecs(nowUtc)).slice(11, 16);
}

/** The second of now. */
export const utcNow = (): number => Math.floor(Date.now() / 1_000);
