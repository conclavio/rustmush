// The decoy canister at the bay (doc 53 units CL.13b and CL.35b). A job for the decoy rack is one more row of the quote, so
// the planner of the munitions shows it by what the server sent. The words of the desk are in `bay_desk_words.json`.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { expect, it } from "vitest";

import { bayFacts } from "./bayDesk";
import { buildMunitionsRestockPlan, SHIPPED_MUNITIONS } from "./economy";
import { asRow, listOf, type Row } from "./worldFeeds";

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/bay_desk_words.json"), "utf8")) as { cases: { name: string; row: Row }[] };
const { row } = cases.find(({ name }) => name.startsWith("a ship short of decoy canisters"))!;
const job = asRow(listOf(asRow(row["quote"])["jobs"])![0]!["job"]);

it("puts the canisters of a decoy job into the munitions planner, less what is in the hold", () => {
  const good = String(job["good"]);
  const units = Number(job["units"]);
  expect(SHIPPED_MUNITIONS.some(({ goodId }) => goodId === good)).toBe(true);
  const of = (held: number) =>
    buildMunitionsRestockPlan({ venueId: "ceres", stowage: { cargoLines: [{ good, qty: held }] } }, bayFacts(row)).rows.find(({ goodId }) => goodId === good);
  expect(of(1)).toMatchObject({ missingRoundsInBay: job["rounds"], unitsNeededForBay: units, stowedUnits: 1, shortfallUnits: units - 1 });
  expect(of(units)).toMatchObject({ shortfallUnits: 0, verdict: "stowed" });
});
