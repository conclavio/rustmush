// The words of the jobs, the crew, the passengers and the salvage (doc 53 unit CL.37). `jobs_desk_words.json` is read by
// the tests of the web and the terminal: the same answer makes the same lines, the same acts and the same reasons in both.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { haulRow } from "../fixtures/jobRows";
import { sample } from "../fixtures/recordedServer";
import type { BayGroup } from "./bayDesk";
import { boardDesk, crewDesk, forHireDesk, jobFacts, passengersDesk, rosterFacts, salvageDesk, usedHullsDesk, voyagesOf, workDesk } from "./jobsDesk";
import { asRow, listOf, type Row } from "./worldFeeds";

interface Case {
  name: string;
  desk: "board" | "work" | "for_hire" | "crew" | "passengers" | "salvage" | "used_hulls";
  /** One of the server's own sample files, or null for `frame`. */
  sample: string | null;
  frame: Row | null;
  /** The port that the player plans for. */
  route?: string;
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/jobs_desk_words.json"), "utf8")) as { cases: Case[] };

const DESKS: Record<Case["desk"], (frame: Row, route?: string) => BayGroup[]> = {
  board: (frame, route) => boardDesk(frame["board"], frame["now_ic"], route),
  work: (frame) => workDesk(frame["work"], frame["now_ic"]),
  for_hire: (frame) => [forHireDesk(frame["crew_for_hire"])],
  crew: (frame) => crewDesk(frame["crew"]),
  passengers: (frame) => passengersDesk(frame["passengers"]),
  salvage: (frame) => salvageDesk(frame["salvage"], frame["now_utc"]),
  used_hulls: (frame) => [usedHullsDesk(frame["used_hulls"])],
};

/** The lines of a desk and their acts as the file has them. */
function wordsOf(groups: BayGroup[]): string[] {
  return groups.flatMap(({ title, lines }) => [
    `== ${title}`,
    ...lines.flatMap(({ text, act }) => {
      if (!act) return [text];
      const does = `${act.names} -> ${act.command}${act.twice ? "" : " (one press)"}`;
      return [text, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
    }),
  ]);
}

describe("the jobs, the crew, the passengers and the salvage", () => {
  it.each(cases)("say the same as the other clients: $name", ({ desk, sample: file, frame, route, words }) => {
    expect(wordsOf(DESKS[desk](file ? sample(file) : frame!, route))).toEqual(words);
  });

  it("cover every desk", () => {
    expect(new Set(cases.map(({ desk }) => desk))).toEqual(new Set(Object.keys(DESKS)));
  });
});

describe("what the planner cards read", () => {
  const board = sample("port_jobs.json")["board"];

  it("is a job that the player can take now, with a pay that is agreed", () => {
    expect(jobFacts(board).map(({ take, endsAt, payMinor, bondMinor, massKg, volumeL }) => [take.command, endsAt, payMinor, bondMinor, massKg, volumeL])).toEqual([
      ["+haul/accept 19 go", "stickney", 20_000, 15_000, 3_000, 1_200],
      ["+salvage/accept #585 go", "ceres", 2_000_000, 400_000, 0, 0],
      ["+escort/accept 20 with=#468 go", "stickney", 30_000, 0, 0, 0],
      ["+escort/accept 17 with=#468 go", "", 10_000, 0, 0, 0],
    ]);
  });

  it("leaves out a job whose load, pay or bond was not sent, and reads nothing from no board", () => {
    const row = haulRow({ good: "metals", massKg: 3_000, volumeL: 1_200 });
    for (const key of ["pay_minor", "bond_minor", "is_negotiable"]) {
      const { [key]: _, ...rest } = row;
      expect(jobFacts({ rows: [rest] }), key).toEqual([]);
    }
    expect(jobFacts({ rows: [{ ...row, haul: { ...asRow(row["haul"]), mass_kg: null } }] })).toEqual([]);
    expect(jobFacts(undefined)).toEqual([]);
  });

  it("is the wages and the fares, and nothing while a wage or a list was not read", () => {
    const crew = sample("port_jobs_crew.json")["crew"];
    const passengers = sample("port_fleet.json")["passengers"];
    expect(rosterFacts(crew, passengers)).toEqual({ crewCount: 1, dailyWageMinor: 1_000, passengers: [{ fareMinor: 35_000, invite: null }] });
    expect(rosterFacts(undefined, passengers)).toBeNull();
    expect(rosterFacts(crew, null)).toBeNull();
    // A record that cannot be read is left out of its list.
    const short = { rows: [], total: null, record_unreadable: true };
    expect(rosterFacts(short, passengers)).toBeNull();
    expect(rosterFacts(crew, short)).toBeNull();
    const { daily_wage_minor: _, ...unknown } = listOf(crew)![0]!;
    expect(rosterFacts({ rows: [unknown] }, passengers)).toBeNull();
    const booked = { ...listOf(passengers)![0]!, phase: "booked", can_board: true };
    expect(rosterFacts(crew, { rows: [booked, { ...booked, phase: "canceled" }] })!.passengers.map(({ invite }) => invite?.command)).toEqual(["+passage/board #801"]);
  });

  it("is each port that a job of the player's ends at, once", () => {
    const work = asRow(sample("port_jobs.json")["work"]);
    expect(voyagesOf(work)).toEqual([
      { venue: "stickney", name: "Stickney Yards" },
      { venue: "ceres", name: "Ceres Freeport" },
    ]);
    // Who posted a haul does not carry it.
    expect(voyagesOf({ rows: [{ ...listOf(work)![0]!, roles: ["poster"] }] })).toEqual([]);
  });
});
