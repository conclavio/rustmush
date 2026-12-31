// What the Squad window makes of `party` and `port.operations` (doc 53 unit CL.38a) and of `home` (CL.56), read from the
// server's own samples.
// The window itself is tested in `TacsimSquadDesks.test.ts`.
import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import type { SectionView } from "../stores/portFeeds.svelte";
import {
  type Act,
  admittedGuests,
  bayLine,
  billetCards,
  createParty,
  fieldCards,
  FIELD_OLD,
  FIELD_UNKNOWN,
  givenRoles,
  guestPlaces,
  homeCards,
  IN_FIELD,
  invitationCards,
  invitationTimes,
  rigTermTimes,
  invitedPeople,
  leaseOffers,
  noContactAct,
  noRowsLine,
  partyCards,
  quietAct,
  rigCards,
  unreadLine,
  voidCard,
} from "./squadFeeds";

type Row = Record<string, unknown>;

const party = sample("party.json");
const cab = sample("port_operations_cab.json");
const field = sample("port_operations_field.json");
const live = sample("port_operations.json");
const home = sample("home.json");
const rowsOf = (list: unknown): Row[] => (list as { rows: Row[] }).rows;
/** A list with one row, with other values. A value of `undefined` takes the field away. */
const one = (row: Row, values: Row = {}): Row => {
  const kept = Object.entries({ ...row, ...values }).filter(([, value]) => value !== undefined);
  return { rows: [Object.fromEntries(kept)], total: 1, truncated: false };
};
const sends = (acts: readonly Act[]) => acts.map(({ label, command }) => [label, command]);

describe("parties", () => {
  const [mine, theirs] = rowsOf(party["parties"]) as [Row, Row];

  it("draws each button from its gate, and names the party and the person by number", () => {
    const [own, locked] = partyCards(party["parties"], party);
    expect(own).toMatchObject({ id: "0", name: "Wrecking Crew", state: "forming", isLocked: false, leader: "Ann" });
    expect(sends([own!.leave, own!.disband])).toEqual([["Leave", "+party/leave 0"], ["Disband", "+party/disband 0"]]);
    expect(own!.members!.map(({ name, note, out }) => [name, note, out.command])).toEqual([
      ["Ann", "", null],
      ["Bob", "face", "+party/kick 0 #3"],
    ]);
    expect(own!.invited!.map(({ name, note, out }) => [name, note, out.command])).toEqual([
      ["Cid", "runs out in 7d", "+party/uninvite 0 #4"],
    ]);
    expect(own!.reasons).toEqual(["Remove: You lead that party; use +party/disband to end it."]);

    expect(locked).toMatchObject({ state: "locked to a job", isLocked: true });
    expect([locked!.leave, locked!.disband, locked!.invite, locked!.setRole].every(({ disabled }) => disabled)).toBe(true);
    expect(locked!.reasons).toEqual([
      "Leave: That party is locked to a job; its roster cannot change until the job's terms are amended.",
      "Disband, Invite, Set Role, Remove: You do not lead that party.",
    ]);
  });

  it("knows no more than the server said", () => {
    const bare = partyCards({ rows: [{ id: 4 }] }, {})[0]!;
    expect(bare).toMatchObject({ name: "unknown", state: "unknown", leader: "unknown", members: null, invited: null });
    expect(bare.reasons).toEqual(["Leave, Disband, Invite, Set Role: The server did not say whether you can."]);
    // Without its number there is no party to act on.
    const lost = partyCards(one(mine, { id: undefined }), party)[0]!;
    expect(lost.leave).toMatchObject({ disabled: true, command: null, reason: "The server did not say which one it is." });
    const gone = partyCards(one(theirs, { leader: { id: "#6", name: null } }), party)[0]!;
    expect(gone.leader).toBe("somebody who has left the game");
    expect(createParty({ can_create: false, create_blocked_text: "You already lead 5 parties." })).toMatchObject({
      disabled: true, reason: "You already lead 5 parties.",
    });
    expect(createParty({}).disabled).toBe(true);
  });

  it("takes an invitation up only while its gate is open, and knows when it runs out", () => {
    const [open, full] = invitationCards(party["invitations"], party);
    expect(open).toMatchObject({ title: "#2 Long Haul", detail: "Invited by Eve, runs out in 7d" });
    expect(sends(open!.acts)).toEqual([["Accept", "+party/accept 2"], ["Decline", "+party/decline 2"]]);
    expect(full!.acts[0]).toMatchObject({ disabled: true, reason: "That party is full (8 members)." });
    const times = invitationTimes(party["parties"], party["invitations"]);
    expect(times.map(({ expiresUtc }) => expiresUtc)).toEqual([605_800, 605_800, 605_800]);
    const [row] = rowsOf(party["invitations"]) as [Row];
    expect(invitationCards(one(row, { expires_utc: undefined }), party)[0]!.detail).toContain("runs out: unknown");
    expect(invitationCards(one(row, { expires_utc: 1_000 }), party)[0]!.detail).toContain("has run out");
  });

  it("finds what was typed among the people of that party alone", () => {
    expect(invitedPeople("0 cid", party["parties"])).toEqual(["#4"]);
    expect(invitedPeople("0 #4", party["parties"])).toEqual(["#4"]);
    expect(invitedPeople("1 Cid", party["parties"])).toEqual([]);
    expect(givenRoles("0 #3=face", party["parties"])).toEqual(["#3"]);
    expect(givenRoles("0 #3=", party["parties"])).toEqual([]);
    expect(givenRoles("0 Ann=", party["parties"])).toEqual(["#2"]);
  });
});

describe("fields", () => {
  const fields = field["active_fields"] as Row;
  const [row] = rowsOf(fields) as [Row];
  const [own, other] = row["parties"] as [Row, Row];

  const view = (data: unknown, old = false): SectionView => ({ state: "data", data, frame: field, old, trouble: null });

  it("gives the leader the marks of the others, each from its gate", () => {
    const [card] = fieldCards(view(fields));
    expect(card).toMatchObject({
      title: "Field #1 is open on Occator Rim",
      detail: "Your party is A; 2 parties are on the ground.",
      units: ["Salt Moth (you are aboard)"],
      partiesLine: "",
    });
    expect(card!.parties!.map(({ letter, mark, tone }) => [letter, mark, tone])).toEqual([["B", "hostile", "hostile"]]);
    expect(sends(card!.parties![0]!.acts)).toEqual([
      ["Hostile", "+field/mark occator_port#1/B=hostile"],
      ["Friendly", "+field/mark occator_port#1/B=friendly"],
      ["Clear Mark", "+field/mark occator_port#1/B=clear"],
    ]);
    const old = fieldCards(view(fields, true))[0]!;
    expect(old.parties![0]!.acts.map(({ command }) => command)).toEqual([null, null, null]);
    expect(old.reasons).toEqual([`Hostile, Friendly, Clear Mark: ${FIELD_OLD}`]);
    for (const lost of [{ site: undefined }, { ordinal: undefined }]) {
      const reasons = ["Hostile, Friendly, Clear Mark: The server did not say which one it is."];
      expect(fieldCards(view(one(row, lost)))[0]!.reasons).toEqual(reasons);
    }
    const elsewhere = { ...other, can_mark: false, mark_blocked_text: "+field/mark reaches the field on Ahuna Flank." };
    const shut = fieldCards(view(one(row, { parties: [own, elsewhere] })))[0]!;
    expect(shut.parties![0]!.acts.map(({ command }) => command)).toEqual([null, null, null]);
    expect(shut.reasons).toEqual(["Hostile, Friendly, Clear Mark: +field/mark reaches the field on Ahuna Flank."]);
  });

  it("tells a mark of the stance, no mark and one that is not there apart", () => {
    const mark = (values: Row) => fieldCards(view(one(row, { parties: [{ ...other, ...values }] })))[0]!.parties![0]!.mark;
    expect(mark({ mark: null })).toBe("no mark");
    expect(mark({ is_hostile_by_stance: true })).toBe("hostile, which an organization of yours declared");
    const { mark: _, ...bare } = other;
    expect(fieldCards(view(one(row, { parties: [bare] })))[0]!.parties![0]!.mark).toBe("unknown");
    // Its pilots and crew mark nobody.
    expect(fieldCards(view(one(row, { parties: null })))[0]).toMatchObject({
      parties: null, partiesLine: "The leader of your party marks the others.",
    });
    expect(fieldCards(view(one(row, { parties: undefined })))[0]!.partiesLine).toBe("The other parties: unknown");
  });

  it("opens no field while the player is in one, or nobody knows", () => {
    expect(noContactAct(view(fields))).toBe(IN_FIELD);
    expect(noContactAct(view(live["active_fields"]))).toBeNull();
    expect(noContactAct({ state: "loading" })).toBe(FIELD_UNKNOWN);
    expect(noContactAct(view(live["active_fields"], true))).toBe(FIELD_UNKNOWN);
    expect(noContactAct(view(fields, true))).toBe(FIELD_UNKNOWN);
    expect(noContactAct(view({}))).toBe(FIELD_UNKNOWN);
    // Nobody can tell whose field it was that does not read.
    const unread = { ...(live["active_fields"] as Row), record_unreadable: true };
    expect(noContactAct(view(unread))).toBe(FIELD_UNKNOWN);
    expect([noRowsLine(unread, "None."), unreadLine(unread)]).toEqual(["", "A record cannot be read, so there can be more."]);
    expect(noRowsLine({}, "None.")).toBe("What is in this list is unknown.");
  });

  it("says what a void cancels", () => {
    const offer = fields["void_offer"] as Row;
    expect(voidCard(offer).lines).toEqual([
      "Your party fired on a friend. A void cancels 1 change of standing. Yours:",
      "Field #1 on Occator Rim, party B: Skulk Syndicate -4",
      "Your next command ends this offer, whatever it is.",
    ]);
    expect(voidCard(offer).act.command).toBe("+field/void");
    const held = voidCard({ ...offer, can_void: false, void_blocked_text: "You are held aboard the Salt Moth." });
    expect(held.act).toMatchObject({ disabled: true, reason: "You are held aboard the Salt Moth." });
    const change = (offer["changes"] as Row[])[0]!;
    const hidden = { ...change, effects: [{ faction_name: null, delta: 3 }] };
    expect(voidCard({ ...offer, change_count: 2, changes: [hidden] }).lines.slice(0, 2)).toEqual([
      "Your party fired on a friend. A void cancels 2 changes of standing. Yours:",
      "Field #1 on Occator Rim, party B: a faction that hides itself +3",
    ]);
    expect(voidCard({}).lines[1]).toBe("unknown");
  });
});

describe("rigs", () => {
  const rigs = cab["rigs"] as Row;
  const [row] = rowsOf(rigs) as [Row];
  const [owned] = rowsOf(field["rigs"]).slice(1) as [Row];
  const card = (values: Row = {}) => rigCards(one(row, values))[0]!;
  const terms = {
    is_write_off: false, restoration_minor: 12_000, restoration_text: "120.00cr", deposit_released_minor: 488_000,
    deposit_released_text: "4880.00cr", debt_minor: 0, debt_text: "0.00cr",
  };

  it("shows a rig as `+tv` prints it, with its cab", () => {
    expect(card()).toMatchObject({
      title: "Rig 1: OWP-TV-01, of the Quiet Finch",
      charge: "100% charge",
      lease: "leased for 168d more (IC)",
      detail:
        "in the bay · hopper 0 of 12 t · posture: return · " +
        "loans: operate crew (you can lend it on), deploy, command assigned ai (you can lend it on), recover load",
    });
    // The player sits in it.
    expect(sends(card().acts)).toEqual([
      ["Leave Cab", "+tv/1 leave"],
      ["Posture: Return", "+tv/1 posture return"],
      ["Posture: Guard", "+tv/1 posture guard"],
      ["Posture: Hold", "+tv/1 posture hold"],
      ["Clear Plan", "+tv/1 plan clear"],
    ]);
    const outside = card({ cab: { ...(row["cab"] as Row), is_inside: false } });
    expect(outside.acts[0]).toMatchObject({ label: "Board Cab", command: "+tv/1 board" });
    expect(card({ hopper_kg: 1_250, queued_unload: true }).detail).toContain(
      "hopper 1.25 of 12 t · it empties into the hold as soon as there is room",
    );
  });

  it("signs for the loans of a rig, once, and offers it no more when that is done", () => {
    expect(card().sign.offered).toBe(false);
    const sign = card({ can_sign_loans: true });
    expect(sign.sign).toMatchObject({ label: "Sign Loans", disabled: false, command: "+tv/1/permissions go" });
    expect(sign.signNames).toBe("signs for the equipment loans of rig 1 (OWP-TV-01)");
    const shut = card({ can_sign_loans: false, sign_loans_blocked_text: "Not here." });
    expect(shut.sign.command).toBeNull();
    expect(shut.reasons).toContain("Sign Loans: Not here.");
  });

  it("says where the lease stands, and guesses none", () => {
    expect(rigCards(one(owned))[0]!.lease).toBe("yours by title, no lease");
    expect(card({ lease_ended: true }).lease).toBe("its lease has ended: hand it back");
    expect(card({ status: "forfeit" }).lease).toBe("its deposit is forfeit: hand it back");
    expect(card({ past_term: true, owed_text: "1400.00cr" }).lease).toBe(
      "past its term: you owe 1400.00cr at your next lease or return",
    );
    for (const gone of ["past_term", "lease_ended", "remaining_term_ic_secs"]) {
      expect(card({ [gone]: undefined }).lease, gone).toBe("lease: unknown");
    }
    expect(card({ charge_pct: undefined, hopper_kg: undefined }).detail).toContain("hopper unknown");
    expect(card({ charge_pct: undefined }).charge).toBe("unknown% charge");
  });

  it("hands a rig back only when the server said what that costs", () => {
    expect(card().handBack).toMatchObject({ disabled: true, reason: expect.stringMatching(/^Crew are still inside/) });
    const open = card({ can_return: true, return_terms: terms });
    expect(open.handBack.command).toBe("+tv/1 lease return go");
    expect(open.handBackNames).toBe(
      "hands rig 1 (OWP-TV-01) back to Occator. Its damage costs 120.00cr. 4880.00cr of the deposit comes back.",
    );
    const names = (values: Row) => card({ can_return: true, return_terms: { ...terms, ...values } }).handBackNames;
    expect(names({ restoration_minor: 0 })).not.toContain("damage");
    expect(names({ restoration_minor: null, debt_minor: 5_000, debt_text: "50.00cr" })).toBe(
      "hands rig 1 (OWP-TV-01) back to Occator. It is past repair: Occator keeps the deposit. You still owe 50.00cr.",
    );
    expect(names({ is_write_off: true, restoration_minor: null })).toContain("It is a wreck and will not come back");
    for (const gone of [undefined, null, { ...terms, debt_minor: undefined }, { ...terms, deposit_released_text: undefined }]) {
      expect(card({ can_return: true, return_terms: gone }).handBack).toMatchObject({
        command: null, reason: "The server did not say what the return costs.",
      });
    }
  });

  it("knows when the next term of each rig ends, and for a late one the term after that", () => {
    const [lease] = rowsOf(live["rigs"]) as [Row];
    const [ends, term] = [Number(lease["term_ends_ic"]), Number(lease["term_ends_ic"]) - Number(lease["leased_at_ic"])];
    const at = (ic: number) => [{ expiresUtc: Number(live["now_utc"]) + (ic - Number(live["now_ic"])) / 24 }];
    const times = (patch: Row) => rigTermTimes({ rows: [{ ...lease, ...patch }] }, live);
    expect(times({})).toEqual(at(ends));
    expect(times({ past_term: true, terms_due: 2 })).toEqual(at(ends + 2 * term));
    // After a renewal the lease has two paid terms behind it.
    expect(times({ past_term: true, terms_due: 1, terms_paid: 2, leased_at_ic: ends - 2 * term })).toEqual(at(ends + term));
    for (const over of [{ lease_ended: true }, { status: "forfeit" }, { past_term: null }, { past_term: undefined }]) {
      expect(times(over)).toEqual([]);
    }
    expect(times({ term_ends_ic: undefined })).toEqual([{ expiresUtc: null }]);
  });

  it("names what is owed for rigs past their term before a lease and a return", () => {
    const late = { ...row, past_term: true, owed_minor: 140_000, owed_text: "1400.00cr" };
    const asked = { ...row, slot: 2, mark: "OWP-TV-02", tv_id: "#565", can_return: true, return_terms: terms };
    const offer = { ...(rigs["lease_offers"] as Row[])[1]!, can_lease: true, lease_blocked_text: null };
    const list = (first: Row, values: Row = {}): Row => ({
      ...one(first), rows: [...rowsOf(one(first)), asked, owned], lease_offers: [offer], ...values,
    });
    const settles =
      " First Occator takes what you owe for rigs past their term: 1400.00cr for rig 1 (OWP-TV-01). It keeps the deposit of each that your account cannot pay for.";
    expect(rigCards(list(late))[1]!.handBackNames).toBe(
      `hands rig 2 (OWP-TV-02) back to Occator. Its damage costs 120.00cr. 4880.00cr of the deposit comes back.${settles}`,
    );
    expect(leaseOffers(list(late))![0]!.names).toBe(
      // Without the 1400.00cr: the server takes the deposit when the account cannot pay them.
      `takes 17,500.00 Cr: 2500.00cr for 168 IC days, and 15000.00cr held as a deposit.${settles}`,
    );
    const unknown = "It is not known what Occator takes first for rigs past their term.";
    for (const list_ of [
      list({ ...late, owed_text: undefined }), list({ ...late, past_term: undefined }),
      list(late, { truncated: true }), list(late, { record_unreadable: true }),
    ]) {
      expect(rigCards(list_)[1]!.handBack).toMatchObject({ command: null, reason: unknown });
      expect(leaseOffers(list_)![0]!.lease).toMatchObject({ command: null, reason: unknown });
    }
  });

  it("works no rig that its number does not reach, and none of a lease that is over", () => {
    const away =
      "Posture: Return, Posture: Guard, Posture: Hold: The command +tv/1 does not reach this rig now, only the rig that you fly or those of the ship that you command.";
    // No other rig has the number, so the server answers for the plan.
    const alone = card({ is_reached_by_tv: false });
    expect(alone.acts.map(({ command }) => command)).toEqual(["+tv/1 leave", null, null, null, "+tv/1 plan clear"]);
    expect(alone.reasons).toContain(away);
    const taken = "Clear Plan: Another rig has its number (1) now.";
    const mine: Row = { ...row, is_reached_by_tv: false };
    const other = { ...row, tv_id: "#900" };
    const reasons = (list: Row) => rigCards(list)[0]!.reasons;
    expect(reasons({ ...one(mine), rows: [mine, other] })).toEqual(expect.arrayContaining([away, taken]));
    expect(reasons({ ...one(mine), rows: [mine, { ...other, is_reached_by_tv: null }] })).not.toContain(taken);
    const bay = (holder: string, tv_id: unknown) => ({ ...one(mine), bay: { slots: [{ slot: 1, holder, mark: null, tv_id }] } });
    expect(reasons(bay("other", null))).toContain(taken);
    expect(reasons(bay("own", mine["tv_id"]))).not.toContain(taken);
    expect(reasons(bay("empty", null))).not.toContain(taken);
    expect(card({ is_reached_by_tv: null, cab: null, can_return: null }).acts).toEqual([]);
    expect(card({ is_reached_by_tv: undefined }).reasons[0]).toContain("The server did not say whether you can.");
    expect(card({ slot: undefined }).acts.every(({ disabled }) => disabled)).toBe(true);
  });

  it("names the slots, the price of each lease and what is not known of them", () => {
    expect(bayLine(rigs)).toBe("The bay of the Quiet Finch: 1 OWP-TV-01, yours; 2 empty.");
    expect(bayLine(field["rigs"])).toMatch(/^The Brine Lark has no vehicle bay;/);
    expect(bayLine({})).toBe("The bay: unknown");
    const offers = leaseOffers(rigs)!;
    expect(offers.map(({ title, lease }) => [title, lease.command])).toEqual([
      ["Prospector", null], ["Escort", null], ["Tender", null], ["Wrecker", null],
    ]);
    const lease = (values: Row) => {
      const offer = (rigs["lease_offers"] as Row[])[1]!;
      return leaseOffers({ rows: [], lease_offers: one(offer, { can_lease: true, lease_blocked_text: null, ...values })["rows"] })![0]!;
    };
    expect(lease({}).lease.command).toBe("+tv/lease escort go");
    expect(lease({ design: null }).lease.command).toBe("+tv/lease go");
    expect(lease({}).names).toBe("takes 17,500.00 Cr: 2500.00cr for 168 IC days, and 15000.00cr held as a deposit.");
    for (const gone of ["fee_minor", "deposit_minor", "design"]) {
      expect(lease({ [gone]: undefined }).lease, gone).toMatchObject({
        command: null, reason: "The server did not say how much it is.",
      });
    }
    expect(leaseOffers({})).toBeNull();
    expect([quietAct(rigs), quietAct(live["rigs"]), quietAct({})].map(({ label, command }) => [label, command])).toEqual([
      ["Hear Soundings", "+tv/quiet off"], ["Mute Soundings", "+tv/quiet on"], ["Mute Soundings", null],
    ]);
  });
});

describe("billets", () => {
  const [seat] = rowsOf(cab["stations"]) as [Row];
  const card = (values: Row = {}) => billetCards(one(seat, values))[0]!;

  it("acts on a station by the unit's number", () => {
    expect(card()).toMatchObject({ title: "OWP-TV-01 · pilot", detail: "Role: pilot", isFocused: true });
    expect(sends([...card().acts, card().giveUp!])).toEqual([
      ["Release Focus", "+focus/release"],
      ["Request Handoff", "@station/handoff #564/pilot"],
      ["Give Up Control", "@station/release #564/pilot"],
    ]);
    // On a station that the player does not drive the server knows neither of the last two.
    const [away] = billetCards(live["stations"]);
    expect(sends(away!.acts)).toEqual([["Take Control", null]]);
    expect(away!.giveUp).toBeNull();
    expect(away!.reasons).toEqual(["Take Control: You are not at Salt Moth's console; move there first."]);
    expect(card({ is_focused: false }).acts[0]!.command).toBe("+focus #564/pilot");
  });

  it("leaves the seat of somebody whom the player directs, and guesses nothing", () => {
    const directed = card({ directs_id: "#9", directs_name: "Mitya", can_focus: false, can_handoff: false, can_release: false });
    expect(directed).toMatchObject({ detail: "You direct Mitya", acts: [], reasons: [] });
    expect(sends([directed.giveUp!])).toEqual([["Leave Seat", "+seat/leave"]]);
    // Nobody can accept a seat again that somebody left.
    expect(directed.giveUpNames).toBe("gives up your seat at OWP-TV-01 · pilot for good");
    const bare = billetCards({ rows: [{}] })[0]!;
    expect(bare).toMatchObject({ title: "unknown · unknown", detail: "Role: unknown", isFocused: false });
    expect([...bare.acts, bare.giveUp!].every(({ disabled }) => disabled)).toBe(true);
  });
});

describe("homes", () => {
  const [paid, , review] = rowsOf(home["homes"]) as [Row, Row, Row];
  const card = (values: Row) => homeCards(one(paid, values))[0]!;

  it("tells what the server tells, and of a home under review nothing but that", () => {
    const [loft, flat, attic] = homeCards(home["homes"]);
    expect(sends([loft!.admit!, loft!.leave!])).toEqual([["Admit", "+home/leave #0"], ["Move Out", "+home/leave #0"]]);
    expect([loft!.guestsLine, loft!.leaveNames]).toEqual(["Guests: 0 of 16", "moves you out of Loft (#0) for good and ends the home for everybody"]);
    expect(flat!.guests.map(({ name, sendAway }) => [name, sendAway.command])).toEqual([["Gale", "+guest remove #11 home=#1"]]);
    expect(flat!.leaveNames).toBe("moves you out of The Flat (#1) for good");
    expect(attic).toMatchObject({ property: "Attic", status: "under review", guestsLine: "", guests: [], admit: null, leave: null });
    expect(homeCards(one(review))[0]!.lines).toHaveLength(1);
    expect(guestPlaces(home["guest_of"])).toEqual(["Garden"]);
  });

  it("says that what is not there is unknown, and lets nobody move out blind", () => {
    const bare = homeCards({ rows: [{}] })[0]!;
    expect(bare).toMatchObject({ id: "unknown", property: "unknown", status: "unknown", guestsLine: "Guests: unknown" });
    expect(bare.lines).toEqual(["Tenants: unknown", "Funding: unknown", "Inspection: unknown", "Whether staff were asked to decide: unknown"]);
    expect([bare.admit!.command, bare.leave!.command]).toEqual([null, null]);

    const blind = card({ leaving_ends_it_for_all: undefined });
    expect(blind.leave!.disabled).toBe(true);
    expect(blind.reasons).toEqual(["Move Out: The server did not say whether it ends the home for everybody."]);
    expect(card({ tenancy_id: undefined }).reasons).toEqual(["Admit, Move Out: The server did not say which one it is."]);
    expect(card({ guests: [{ name: "Gale" }] }).guests[0]!.sendAway.command).toBeNull();
    expect(card({ funding: { kind: "exact", contract_id: 4, obligation_id: null } }).lines).toContain("Funding: exact, contract #4, rent obligation none yet");
  });

  it("finds whom the player let in by name or number, in that home alone", () => {
    expect(["1 gale", "1 #11", "0 Gale", "1 Gal"].map((words) => admittedGuests(words, home["homes"]))).toEqual([["#11"], ["#11"], [], []]);
  });
});
