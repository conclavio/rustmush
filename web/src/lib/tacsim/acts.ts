/**
 * **The acts that spend or end something**, by the server's list (`crates/mush-proto/src/acts.rs`, Q-53-7), which
 * `reference.json` carries. All three clients are held to the lines of `fixtures/act_lines.json`.
 */
import reference from "./reference.json";

export interface Act {
  readonly command: string;
  /** The words that come first after the command, or "" when any will do. */
  readonly words: string;
  /** What a line ends with that does the act: without it the server only states the terms. */
  readonly ends: string;
  readonly kind: string;
  /** What the act does, for a first press that knows no more of it. */
  readonly says: string;
}

export const ACTS: readonly Act[] = reference.acts;

/** The act that `line` does, or null when one press sends it. */
export function actOf(line: string): Act | null {
  const [verb = "", ...rest] = line.trim().toLowerCase().split(/\s+/);
  // `+tv/2 scrap go`: the slot is no part of the command.
  const command = verb.replace(/\/\d+(?=\/|$)/g, "");
  return ACTS.find((act) => act.command === command && startsWith(rest, act.words) && endsWith(line, act.ends)) ?? null;
}

const startsWith = (rest: readonly string[], words: string): boolean =>
  words === "" || words.split(" ").every((word, at) => rest[at] === word);

function endsWith(line: string, ends: string): boolean {
  if (ends !== "go") return line.trimEnd().endsWith(ends);
  // A purchase can still say `max=<minor>` and `to=<vault>` after it.
  return /[\s=]go(?:[\s=]+(?:max|to)[\s=]+[^\s=]+)*$/i.test(line.trimEnd());
}
