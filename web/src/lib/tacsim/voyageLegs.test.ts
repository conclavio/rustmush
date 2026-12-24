// The words of the legs of a passage (doc 53 unit CL.53). The same file of cases and words is read by
// `TacSimVoyageLegsTests.cs` and by the terminal's `voyage_legs/tests.rs`.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { sampledHulls } from "../fixtures/hulls";
import { nextLegIn, voyageLegs } from "./voyageLegs";

interface Case {
  name: string;
  sample: string;
  set?: Record<string, unknown>;
  drop?: string[];
  passed: number;
  again: number | null;
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/voyage_legs_words.json"), "utf8")) as { cases: Case[] };

describe("the legs of a passage", () => {
  it.each(cases)("say the same as the other clients: $name", ({ sample, set, drop, passed, again, words }) => {
    const view = sampledHulls(sample, set, drop);
    if (view.state !== "data") throw new Error("a sample is data");
    const said = voyageLegs(view.data, view.frame, passed).flatMap(({ title, lines }) => [
      `== ${title}`,
      ...lines.map(({ text, warn }) => (warn ? `! ${text}` : text)),
    ]);
    expect(said).toEqual(words);
    const next = nextLegIn(view.data, view.frame);
    expect(next === null ? null : Math.floor(next)).toBe(again);
  });
});
