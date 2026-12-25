// `claims` and `rigs` of `port.operations` for the tests of the cards and maps that read them (doc 53 unit CL.38b).

import { claimFacts, type ClaimsFacts } from "../tacsim/fieldDesk";
import { list } from "./heldFeeds";

type Row = Record<string, unknown>;

const NAMES: Row = { ahuna: "Ahuna Flank", kerwan: "Kerwan Floor", occator: "Occator Rim" };

/** A claim of the player's: `worked` of `floor` tonnes, and the gates that go with them. */
export function ownClaim(venue: string, block: string, worked: number, floor: number, over: Row = {}): Row {
  const renews = worked >= floor;
  return {
    block, site: `${venue}_port`, venue, port_name: NAMES[venue], record_unreadable: false, paper: null,
    claim: { is_own: true, player_held: true, lapsing: false, record_unreadable: false, term_end_ic: 7_000_000, worked_t: worked, floor_t: floor, holder: { name: "Digger" } },
    can_renew: renews, renew_blocked_text: renews ? null : `worked ${worked} of ${floor} t this term`,
    can_release: true, release_blocked_text: null, can_contest: null, contest_blocked_text: null, ...over,
  };
}

/** The section with these claims. The server counts none while a block does not read. */
export const claimsWith = (rows: readonly Row[], over: Row = {}): Row => ({
  ...list(...rows), record_unreadable: false, claims_held: rows.some((row) => row["record_unreadable"] === true) ? null : rows.length, max_claims: Math.max(2, rows.length),
  stake_fee_minor: 400_000, stake_fee_text: "4000.00cr", renew_fee_minor: 200_000, renew_fee_text: "2000.00cr", stakes: [], sites: [], ...over,
});

export const factsOf = (...rows: Row[]): ClaimsFacts => claimFacts(claimsWith(rows))!;

/** The player's rigs, each by its mark with where it is: `bay`, `ground` or `away`. */
export const rigsAt = (places: Readonly<Record<string, string>>): Row =>
  list(...Object.entries(places).map(([mark, kind]) => ({ mark, is_reached_by_tv: true, loans: [], where: { kind } })));
