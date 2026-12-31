// What a rig does now, from when to when: `doing` of a `tv.status` and of a rig of `site.map`. The bar, the pad and each button
// that orders a rig read it here. The terminal's twin is `tui/rig_doing.rs`.

import { hearIcRate, icRate } from "./icRate.svelte";

export interface RigDoing {
  /** In the server's word: `launch`, `drive`, `scan`, `sound`, `mine`, `recover`, `unload`, `dump`. */
  readonly kind: string;
  /** By the clock of the game, in seconds. In a run they are those of the cycle in flight. */
  readonly startedIc: number;
  readonly dueIc: number;
  readonly k: number;
  readonly cycles: number;
  readonly ore: string;
  /** A core from a pocket that nobody has read. */
  readonly isCore: boolean;
}

type Row = Record<string, unknown>;
const rowOf = (v: unknown): Row | null => (typeof v === "object" && v !== null && !Array.isArray(v) ? (v as Row) : null);

/** Reads the `rig` of a `tv.status` or a row of `site.rigs`. Null when the rig does nothing. */
export function readDoing(rig: Row): RigDoing | null {
  const doing = rowOf(rig["doing"]);
  const { kind, started_ic: startedIc, due_ic: dueIc, k, cycles, ore } = doing ?? {};
  if (typeof kind !== "string" || typeof startedIc !== "number" || typeof dueIc !== "number") return null;
  return {
    kind,
    startedIc,
    dueIc,
    k: typeof k === "number" ? k : 1,
    cycles: typeof cycles === "number" ? cycles : 1,
    ore: typeof ore === "string" ? ore : "",
    isCore: kind === "mine" && rowOf(rig["run"])?.["blind"] === true,
  };
}

const WORDS: Readonly<Record<string, string>> = {
  launch: "Going down the ramp",
  drive: "Driving",
  scan: "Scanning",
  sound: "Sounding",
  mine: "Mining",
  recover: "Coming back to the bay",
  unload: "Unloading into the hold",
  dump: "Emptying the hopper",
};
const shortWords = (doing: RigDoing): string => (doing.isCore ? "Coring" : (WORDS[doing.kind] ?? doing.kind));

/** As `Mining carbon ore, cycle 2 of 4`. */
export function doingWords(doing: RigDoing): string {
  const words = shortWords(doing);
  if (doing.kind !== "mine" || doing.isCore) return words;
  return [words, doing.ore && ` ${doing.ore}`, doing.cycles > 1 && `, cycle ${doing.k} of ${doing.cycles}`].filter(Boolean).join("");
}

const FINISHING = "finishing";

/** The real time until the clock of the game shows `dueIc`, as `1:10` or `1 h 05 m`. Empty when nobody has said, and once it has passed. */
export function clockLeft(dueIc: number | null, nowIc: number | null): string {
  if (dueIc === null || nowIc === null) return "";
  const secs = Math.ceil((dueIc - nowIc) / icRate());
  const two = (n: number): string => String(n).padStart(2, "0");
  if (secs <= 0) return "";
  return secs < 3_600 ? `${Math.floor(secs / 60)}:${two(secs % 60)}` : `${Math.floor(secs / 3_600)} h ${two(Math.floor((secs % 3_600) / 60))} m`;
}

/** The time that is left, or that the server has yet to say what is next. */
const left = (doing: RigDoing, nowIc: number | null): string => (nowIc === null ? "" : clockLeft(doing.dueIc, nowIc) || FINISHING);

export function timeLeft(doing: RigDoing, nowIc: number | null): string {
  const time = left(doing, nowIc);
  return time && time !== FINISHING ? `${time} left` : time;
}

/** For a button that is off meanwhile, as `Mining, 1:10`. */
export const busyWords = (doing: RigDoing, nowIc: number | null): string => [shortWords(doing), left(doing, nowIc)].filter(Boolean).join(", ");

/** How much of it is done, from 0 to 1. */
export function doneOf(doing: RigDoing, nowIc: number | null): number {
  const length = doing.dueIc - doing.startedIc;
  if (length <= 0) return 1;
  return nowIc === null ? 0 : Math.min(1, Math.max(0, (nowIc - doing.startedIc) / length));
}

const ORDER = /^\+tv\/(\d+)[ /](\w+)(.*)$/i;

/**
 * Whether the server refuses this order of a rig while a field is open at its site. The rule is that of the calls of
 * `field_gate` in `port/tv.rs`. A rig that has left the field still comes home.
 */
export function isRefusedInField(line: string): boolean {
  const [, , verb = "", rest = ""] = ORDER.exec(line.trim()) ?? [];
  const isStop = verb.toLowerCase() === "mine" && rest.trim().toLowerCase() === "stop";
  return /^(launch|scan|sound|dump|drive|mine|unload|tow|pickup|scrap)$/i.test(verb) && !isStop;
}

/** The rig that this line orders, or null when it orders none. */
export const rigOrdered = (line: string): number | null => (ORDER.test(line) ? Number(ORDER.exec(line)![1]) : null);

/**
 * Whether the server refuses this order of a rig because of what the rig does now. The rule is that of `busy_refusal` and
 * `run_refusal` in `surface/act/commands.rs`: a rig does one act at a time, and one that drills also scans, sounds and looks
 * at a way.
 */
export function isRefused(line: string, doing: RigDoing): boolean {
  const [, , verb = "", rest = ""] = ORDER.exec(line.trim()) ?? [];
  const goes = /(^|\s)go$/i.test(rest);
  const isRun = doing.kind === "mine";
  switch (verb.toLowerCase()) {
    case "launch":
    case "recover":
    case "dump":
    case "unload":
      return true;
    case "mine":
      return rest.trim().toLowerCase() !== "stop";
    case "scan":
    case "sound":
      return !isRun;
    case "drive":
      return goes || !isRun;
    // These say at any time what they would do.
    case "tow":
    case "pickup":
    case "scrap":
      return goes;
    default:
      return false;
  }
}

/** The server counts whole seconds, so what it says is up to a second old. One that is this far behind is a correction. */
const CORRECTED_SECS = 2;

/**
 * The clock of the game. The server says it with each room and with each answer of a port feed. Between two of them it runs on
 * here, at the rate of the game, by the time that the server stamps on each frame: so one that comes late, or again after a
 * break, does not set the clock back.
 */
export class GameClock {
  #read: { ic: number; ts: number } | null = null;
  /** The clock of the server less the one of this page, in milliseconds, by the frame that was the shortest on its way. */
  #ahead = -Infinity;

  /** A frame of the server that was sent at `ts`, in Unix milliseconds. */
  hear(ts: number): void {
    this.#ahead = Math.max(this.#ahead, ts - performance.now());
  }

  /** The server said at `ts` that the game was at `ic`. */
  read(ic: number, ts: number): void {
    this.hear(ts);
    if (this.#read !== null && ts < this.#read.ts) return;
    const known = this.#at(ts) ?? ic;
    this.#read = { ic: known - ic >= CORRECTED_SECS * icRate() ? ic : Math.max(known, ic), ts };
  }

  /**
   * What a frame that was sent at `ts` says of the time and of the rate. Up to then the clock ran at the rate of before. What a
   * rig does has begun, so a clock that is known is not earlier than that.
   */
  readFrame(frame: unknown, ts: number): void {
    const { now_ic: ic, ic_rate: told, rig } = rowOf(frame) ?? {};
    if (typeof ic === "number") {
      this.read(ic, ts);
      if (this.#read?.ts === ts) hearIcRate(told);
    }
    const begun = rowOf(rowOf(rig)?.["doing"])?.["started_ic"];
    const known = this.#at(ts);
    if (typeof begun === "number" && known !== null) this.read(Math.max(begun, known), ts);
  }

  #at(ts: number): number | null {
    return this.#read && this.#read.ic + ((ts - this.#read.ts) / 1_000) * icRate();
  }

  /** The clock of the server in Unix milliseconds, or null before its first frame. */
  get utcMs(): number | null {
    return Number.isFinite(this.#ahead) ? performance.now() + this.#ahead : null;
  }

  /** Null while nobody has said. */
  get now(): number | null {
    return this.#at(performance.now() + this.#ahead);
  }
}
