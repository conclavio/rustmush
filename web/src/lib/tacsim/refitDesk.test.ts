// The words of the desk of the Co-op's yard (doc 53 unit CL.35b). `refit_desk_words.json` is read by the tests of the web and
// of Unity: the same answer makes the same lines, the same acts and the same reasons in each.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { refitDesk } from "./refitDesk";
import { listOf, type Row } from "./worldFeeds";

interface Case {
  name: string;
  /** One of the server's own sample files, or null for `frame`. */
  sample: string | null;
  frame: Row | null;
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/refit_desk_words.json"), "utf8")) as { cases: Case[] };

/** The words of a case, with what the sample has of the ship in the places for it. */
function filled(words: string[], frame: Row): string[] {
  const ship = listOf(frame["hulls"])!.find((row) => row["is_commanded"] === true) ?? {};
  const told: Row = { name: ship["hull_name"], id: ship["hull_id"], class: ship["class"], why: listOf(ship["refit"])?.[0]?.["refit_blocked_text"] };
  return words.map((text) => text.replace(/\{(\w+)\}/g, (_, key: string) => String(told[key])));
}

describe("the desk of the Co-op's yard", () => {
  it.each(cases)("says the same as the other client: $name", ({ sample: file, frame: made, words }) => {
    const frame = file ? sample(file) : made!;
    const said = refitDesk(frame["hulls"], frame).flatMap(({ title, lines }) => [
      `== ${title}`,
      ...lines.flatMap(({ text, act }) => {
        if (!act) return [text];
        expect(act.twice).toBe(true);
        const does = `${act.names} -> ${act.command}`;
        return [text, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
      }),
    ]);
    expect(said).toEqual(filled(words, frame));
  });
});
