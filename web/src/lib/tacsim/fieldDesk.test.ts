// The words of the posture, the captives, the pilot's condition, the claims and the loans of a rig (doc 53 unit CL.38b).
// `field_desk_words.json` is read by the tests of the web, of Unity and, for the loans and the grades, of the terminal.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { sampledHulls } from "../fixtures/hulls";
import { sample } from "../fixtures/recordedServer";
import { yieldBadge } from "../quarry";
import type { BayGroup } from "./bayDesk";
import { captivesDesk, claimFacts, claimsDesk, claimSites, conditionDesk, conditionTimes, postureDesk, registryDesk, rigFacts, rigPlaces } from "./fieldDesk";
import { loansLine } from "./squadFeeds";
import { asRow, listOf, type Row } from "./worldFeeds";

interface Case {
  name: string;
  desk: "condition" | "posture" | "captives" | "claims" | "registry" | "loans" | "grades";
  sample: string;
  set?: Row;
  drop?: string[];
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/field_desk_words.json"), "utf8")) as { cases: Case[] };

const wordsOf = (groups: readonly BayGroup[]): string[] =>
  groups.flatMap(({ title, lines }) => [
    `== ${title}`,
    ...lines.flatMap(({ text, warn, act }) => {
      const said = warn ? `! ${text}` : text;
      if (!act) return [said];
      const does = `${act.names} -> ${act.command}${act.twice ? "" : " (one press)"}`;
      return [said, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
    }),
  ]);

function said({ desk, sample: file, set, drop }: Case): string[] {
  const view = sampledHulls(file, set, drop);
  if (view.state !== "data") throw new Error("a sample is data");
  const { frame } = view;
  const now = frame["now_ic"];
  switch (desk) {
    case "condition":
      return wordsOf(conditionDesk(frame["crew_status"], now));
    case "posture":
      return wordsOf(postureDesk(frame["hulls"], frame));
    case "captives":
      return wordsOf(captivesDesk(frame["captives"], now));
    case "claims":
      return wordsOf(claimsDesk(frame["claims"], now));
    case "registry":
      return wordsOf(registryDesk(frame["claims"], now));
    case "loans":
      return (listOf(frame["rigs"]) ?? []).map(loansLine);
    case "grades":
      return (listOf(asRow(frame["site"])["readings"]) ?? []).map((row) => yieldBadge(row["grade"] as string | null, row["grade_low"] as string | null).label);
  }
}

describe("the desk of the field", () => {
  it.each(cases)("says the same as the other clients: $name", (one) => {
    expect(said(one)).toEqual(one.words);
  });

  it("has a case of each desk", () => {
    expect(new Set(cases.map(({ desk }) => desk)).size).toBe(7);
  });
});

describe("what the cards and the maps read of the claims and the rigs", () => {
  it("asks for the condition again when a captive may ask for extraction, by the player's own clock", () => {
    const frame = { now_ic: 1_000, now_utc: 50 };
    const status = { location: { kind: "captured", extract_from_ic: 1_000 + 24 * 60 } };
    expect(conditionTimes(status, frame)).toEqual([{ expiresUtc: 110 }]);
    expect(conditionTimes({ location: null }, frame)).toEqual([]);
  });

  it("counts the player's claims from the sample, with the server's gate and price", () => {
    const list = sample("port_operations.json")["claims"];
    const row = listOf(list)!.find((claim) => asRow(claim["claim"])["is_own"] === true)!;
    const claim = asRow(row["claim"]);
    const facts = claimFacts(list)!;
    expect(facts).toMatchObject({ held: asRow(list)["claims_held"], cap: asRow(list)["max_claims"], renewFeeMinor: asRow(list)["renew_fee_minor"], unread: 0 });
    expect(facts.claims).toHaveLength(1);
    expect(facts.claims[0]).toMatchObject({ site: row["port_name"], venue: row["venue"], block: row["block"], workedT: claim["worked_t"], floorT: claim["floor_t"] });
    expect(facts.claims[0]!.renew.gate).toMatchObject({ disabled: true, reason: row["renew_blocked_text"] });
    expect(claimSites(list)).toEqual([{ venue: row["venue"], name: row["port_name"] }]);
  });

  it("does not read a claim without its tonnes as one with no work, and knows nothing without a list", () => {
    const row = { block: "C", site: "ahuna_port", claim: { is_own: true, player_held: true, worked_t: null, floor_t: null } };
    expect(claimFacts({ rows: [row, { block: "D", record_unreadable: true, claim: null }] })).toMatchObject({ claims: [], unread: 1, dark: 1, cap: null });
    expect(claimFacts(null)).toBeNull();
    expect(rigFacts(undefined)).toBeNull();
  });

  it("counts the rigs that are the player's now, and says where each is", () => {
    const { rigs } = sample("port_operations_cab.json");
    const row = listOf(rigs)![0]!;
    expect(rigFacts(rigs)).toEqual({ count: 1, loans: listOf(row["loans"])!.length, toSign: false });
    expect(rigFacts({ rows: [{ ...row, is_reached_by_tv: null }, { ...row, can_sign_loans: true }] })).toMatchObject({ count: 1, toSign: true });
    expect(rigPlaces(rigs).get(row["mark"] as string)).toBe(asRow(row["where"])["kind"]);
  });
});
