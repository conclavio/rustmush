// A site with echoes (the lode test): a sounding tells how a pocket sounds and not what it holds, and a rig brings up a mix of
// goods, one core at a time. The words, names and worths are the server's. The terminal's twin is `tui/lode.rs`.

import { amount } from "./fullHold";

type Row = Record<string, unknown>;
const rowOf = (v: unknown): Row | null => (typeof v === "object" && v !== null && !Array.isArray(v) ? (v as Row) : null);
const strOf = (v: unknown): string => (typeof v === "string" ? v : "");
const numOf = (v: unknown): number => (typeof v === "number" && Number.isFinite(v) ? v : 0);

export type EchoStrength = "odd" | "strong" | "faint";

/** The `hint` of a reading. An odd echo has no group. */
export interface EchoHint {
  readonly group: string | null;
  readonly strength: EchoStrength;
}

/** One good in a hopper. */
export interface HopperGood {
  readonly good: string;
  readonly label: string;
  readonly unit: string;
  readonly qty: number;
  readonly worthCr: number;
  /** The server marks the best mineral of each group. */
  readonly prize: boolean;
}

/** What the drill says of the next core. `yes` is the order for it, or null when the rig cannot take it now. */
export interface DrillAsk {
  readonly sign: string;
  readonly text: string;
  readonly crushPct: number;
  readonly yes: string | null;
}

/** What the bit stopped on that is no ore. */
export interface DrillFind {
  readonly id: string;
  readonly good: string;
  readonly title: string;
  readonly lines: readonly string[];
}

export function readHint(v: unknown): EchoHint | null {
  const row = rowOf(v);
  const strength = row?.["strength"];
  if (!row || (strength !== "odd" && strength !== "strong" && strength !== "faint")) return null;
  return { group: strOf(row["group"]) || null, strength };
}

/** The mix in a hopper, the most valuable first. Null where the server does not say it, and empty for an empty hopper. */
export function readContents(v: unknown): HopperGood[] | null {
  if (!Array.isArray(v)) return null;
  return v.flatMap((it) => {
    const row = rowOf(it);
    const good = strOf(row?.["good"]);
    if (!row || !good) return [];
    return [{ good, label: strOf(row["label"]) || good, unit: strOf(row["unit"]), qty: numOf(row["qty"]), worthCr: numOf(row["worth_cr"]), prize: row["prize"] === true }];
  });
}

export function readAsk(v: unknown): DrillAsk | null {
  const row = rowOf(v);
  const text = strOf(row?.["text"]);
  return row && text ? { sign: strOf(row["sign"]), text, crushPct: numOf(row["crush_pct"]), yes: strOf(row["yes"]) || null } : null;
}

export function readFind(v: unknown): DrillFind | null {
  const row = rowOf(v);
  const id = strOf(row?.["id"]);
  if (!row || !id) return null;
  const lines = Array.isArray(row["lines"]) ? row["lines"].filter((it): it is string => typeof it === "string") : [];
  return { id, good: strOf(row["good"]), title: strOf(row["title"]), lines };
}

const GROUP_COLORS: Readonly<Record<string, string>> = { metallic: "#c0c4cc", heavy: "#e5b454", briny: "#8fd8e8", dark: "#b98a63" };
const ODD_COLOR = "#e879f9";

/** The color of an echo is that of its group. */
export const echoColor = (hint: EchoHint): string => (hint.strength === "odd" ? ODD_COLOR : (GROUP_COLORS[hint.group ?? ""] ?? "#94a3b8"));

const SHOWN = 4;

/** `2 cases cobalt bloom, 5 cases penny copper, 1 t metal ore`: the best four, and how many kinds more. */
export function hopperWords(contents: readonly HopperGood[]): string {
  const words = contents.slice(0, SHOWN).map((it) => `${amount(it.qty, it.unit)} ${it.label}`).join(", ");
  const more = contents.length - SHOWN;
  return more > 0 ? `${words} and ${more} more` : words;
}

/**
 * The button that takes the next core names its risk. With no clear sign that core can be a last one of 1 t, which nothing
 * crushes, so the number is that of full cores, as in the sentence of the server.
 */
export function deeperLabel(ask: DrillAsk): string {
  if (ask.crushPct === 0) return "Go deeper";
  return `Go deeper (${ask.crushPct} in ${ask.sign === "none" ? "100 full cores" : "100"} crushed)`;
}

/**
 * What a rig has brought up that the player has not been told of. What a rig holds when it is first heard of, as at login,
 * is no news. A rig is named by the caller: a `site.map` has its mark, and a `tv.status` its own number.
 */
export class LodeNews {
  #rigs = new Set<string>();
  #finds = new Set<string>();
  #held = new Map<string, ReadonlyMap<string, number>>();

  /** The news of a find, or null. */
  find(rig: string, slot: number, find: DrillFind | null): string | null {
    const known = this.#rigs.has(rig);
    this.#rigs.add(rig);
    if (!find || this.#finds.has(find.id)) return null;
    this.#finds.add(find.id);
    return known ? `Rig ${slot} brought up a find: ${find.title}` : null;
  }

  /** The news of the best mineral that is new in a hopper, of those that the server marks as a prize, or null. */
  prize(rig: string, slot: number, contents: readonly HopperGood[] | null): string | null {
    if (!contents) return null;
    const before = this.#held.get(rig);
    this.#held.set(rig, new Map(contents.map((it) => [it.good, it.qty])));
    if (!before) return null;
    for (const it of contents) {
      const more = it.qty - (before.get(it.good) ?? 0);
      if (more > 0 && it.prize) {
        return `Rig ${slot} brought up ${amount(more, it.unit)} ${it.label}, about ${Math.round((it.worthCr * more) / it.qty)} cr`;
      }
    }
    return null;
  }

  clear(): void {
    this.#rigs.clear();
    this.#finds.clear();
    this.#held.clear();
  }
}
