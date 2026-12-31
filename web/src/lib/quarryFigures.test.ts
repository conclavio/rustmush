// What the quarry reads out of the figures of `site.map` and `body.ground`, and never out of their words (doc 53 unit CL.38b).

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { factsOf, ownClaim } from "./fixtures/claims";
import { filterGroundSites, groundPassage, matchGroundSiteClaim, parseGroundFrame, parseSiteFrame, rigHopper, summarizeGroundRigFleetTriage, summarizeSiteReadingPortfolio, yieldBadge } from "./quarry";
import { evaluateGroundChartSites } from "./tacsim/trade";

type Row = Record<string, unknown>;
const raw = (name: string): Row => JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/site", name), "utf8")) as Row;
/** A frame whose words say something else than its figures. */
const site = (over: (block: Row) => void) => {
  const frame = raw("site_map.json");
  over(frame["site"] as Row);
  return parseSiteFrame(frame)!.site!;
};
const ground = (over: (sites: Row[]) => void = () => {}) => {
  const frame = raw("body_ground.json");
  over((frame["ground"] as { sites: Row[] }).sites);
  return parseGroundFrame(frame)!.ground!;
};

describe("the figures of the quarry", () => {
  it("counts the readings of the sample by the server's grades", () => {
    const readings = (raw("site_map.json")["site"] as { readings: Row[] }).readings;
    const count = (grade: string): number => readings.filter((row) => row["grade"] === grade).length;
    const { readings: read } = site(() => {});
    expect(summarizeSiteReadingPortfolio(read)).toMatchObject({ totalCount: readings.length, richCount: count("rich"), fairCount: count("fair"), leanCount: count("lean"), unknownCount: 0 });
  });

  it("goes by the grade and not by the words of a row", () => {
    const { readings } = site((block) => {
      (block["readings"] as Row[]).forEach((row) => Object.assign(row, { line: "rich dense bonanza", text: "rich", grade: "lean", grade_low: "barren" }));
    });
    const [first] = readings;
    expect(yieldBadge(first!.grade, first!.grade_low)).toMatchObject({ grade: "lean", label: "Lean or barren" });
  });

  it("reads the hopper in kilograms, and none that does not read", () => {
    const { rigs } = site((block) => Object.assign((block["rigs"] as Row[])[0]!, { hopper: "empty", hopper_kg: 400, hopper_capacity_kg: 12_000 }));
    expect(rigHopper(rigs[0]!)).toEqual({ loadedT: 0.4, capT: 12 });
    expect(rigHopper({ hopper_kg: null, hopper_capacity_kg: 12_000 })).toBeNull();
  });

  it("offers a launch only for a rig that the list of rigs has in the bay", () => {
    const { rigs } = site((block) => {
      const [rig] = block["rigs"] as Row[];
      block["rigs"] = ["A", "B"].map((mark, at) => ({ ...rig, slot: at + 1, mark, cell: null }));
    });
    const next = (places: [string, string][]): string | undefined => summarizeGroundRigFleetTriage(rigs, new Map(places))?.nextAction?.command;
    expect(next([["A", "away"], ["B", "bay"]])).toBe("+tv/2 launch go");
    expect(next([])).toBeUndefined();
  });

  it("plans by the burn and the time of a passage, and by nothing when none is planned", () => {
    const { sites } = ground((rows) => {
      Object.assign(rows[0]!, { passage: "passage 9 h, burn 99 t", passage_burn_t: 3, passage_ic_secs: 7_200 });
      Object.assign(rows[1]!, { passage: "passage 9 h, burn 99 t", passage_burn_t: null, passage_ic_secs: null });
    });
    expect(groundPassage(sites[0]!)).toMatchObject({ burnTonnes: 3 });
    expect(groundPassage(sites[1]!)).toBeNull();
    expect(evaluateGroundChartSites(sites, "metals", null, null).byLetter.get(sites[0]!.letter)).toMatchObject({ burnTonnes: 3 });
    // The way out alone: the way home with ore takes more, and nobody knows it yet.
    const { estHoldGrossMinor, creditsPerFuelTonne } = evaluateGroundChartSites(sites, "metals", null, null).byLetter.get(sites[0]!.letter)!;
    expect(creditsPerFuelTonne).toBe(Math.round(estHoldGrossMinor / 100 / 3));
  });

  it("ranks a site by the grade and the ore of the player's best reading, and one without a reading by neither", () => {
    const { sites } = ground((rows) => {
      Object.assign(rows[0]!, { best_line: "rich metals", best_grade: "barren", best_grade_low: "barren", best_family: "metals" });
      Object.assign(rows[1]!, { best_line: "Your readings: none.", best_grade: "fair", best_grade_low: "fair", best_family: "strategic" });
    });
    const { byLetter } = evaluateGroundChartSites(sites, "metals", null, null);
    expect(byLetter.get(sites[0]!.letter)).toMatchObject({ yieldGrade: "barren", yieldScore: 0 });
    expect(byLetter.get(sites[1]!.letter)).toMatchObject({ yieldGrade: "fair", oreLabel: "Strategic Ore" });
    expect(byLetter.get(sites[2]!.letter)).toMatchObject({ yieldGrade: null, oreLabel: "Metal Ore" });
  });

  it("filters the sites by their free blocks, the best grade and the player's claims", () => {
    const { sites } = ground((rows) => {
      Object.assign(rows[0]!, { tenure: "16 open", open_block_count: 0, commons_block_count: 0, here: false });
      Object.assign(rows[1]!, { best_grade: "rich", best_line: "" });
    });
    const claims = factsOf(ownClaim(sites[0]!.venue, "A", 10, 50), ownClaim(sites[0]!.venue, "B", 50, 50)).claims;
    const letters = (filter: "open" | "rich" | "mine"): string[] => filterGroundSites(sites, filter, claims).map(({ letter }) => letter);
    expect(letters("open")).toEqual(sites.slice(1).map(({ letter }) => letter));
    expect(letters("rich")).toEqual([sites[1]!.letter]);
    expect(letters("mine")).toEqual([sites[0]!.letter]);
    expect(matchGroundSiteClaim(sites[0]!, claims)?.block).toBe("B");
  });
});
