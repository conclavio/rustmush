// The words of the berth for a mind (doc 53 unit CL.36b). `mind_berth_words.json` is read by the tests of the web and of
// Unity: the same answer makes the same lines, the same acts and the same reasons in each.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { mindBerth } from "./mindBerth";
import type { Row } from "./worldFeeds";

interface Case {
  name: string;
  /** One of the server's own sample files, or null for `frame`. */
  sample: string | null;
  frame: Row | null;
  license: string;
  organization: string;
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/mind_berth_words.json"), "utf8")) as { cases: Case[] };

describe("the berth for a mind", () => {
  it.each(cases)("says the same as the other client: $name", ({ sample: file, frame: made, license, organization, words }) => {
    const frame = file ? sample(file) : made!;
    const said = mindBerth(frame["hulls"], frame, license, organization).flatMap(({ title, lines }) => [
      `== ${title}`,
      ...lines.flatMap(({ text, act }) => {
        if (!act) return [text];
        expect(act.twice).toBe(true);
        const does = `${act.names} -> ${act.command}`;
        return [text, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
      }),
    ]);
    expect(said).toEqual(words);
  });
});
