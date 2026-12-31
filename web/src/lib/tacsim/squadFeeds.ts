// What the Squad window shows of the parties, the fields, the rigs and the billets (doc 53 unit CL.38a), from `party`
// and `port.operations`, and of the homes (CL.56), from `home`, as `docs/interface/08-panel-feeds.md` describes them.
// The server decides what a player may do.
// The name of a party and the role of a member are words that somebody wrote: they are shown, and nothing is read from
// them. The twins are `TacSimSquadFeeds.cs` and the terminal's `squad_desk/`.

import { fmtDuration } from "../render";
import { gateButton, type GateButton, type SectionView } from "../stores/portFeeds.svelte";
import {
  buildFieldMarkPartyCommand,
  buildFieldVoidCommand,
  buildTvBoardCommand,
  buildTvLeaseCommand,
  buildTvPlanClearCommand,
  buildTvPostureCommand,
  buildTvQuietCommand,
  buildTvReturnCommand,
  buildTvSignLoansCommand,
} from "./fieldAndRigs";
import {
  buildGuestRemoveCommand,
  buildHomeLeaveCommand,
  buildStationCommand,
} from "./quartersAndRelay";
import {
  buildPartyAcceptCommand,
  buildPartyDeclineCommand,
  buildPartyDisbandCommand,
  buildPartyKickCommand,
  buildPartyLeaveCommand,
  buildPartyUninviteCommand,
} from "./squadAndLog";
import { icRate } from "./icRate.svelte";
import { formatMinorCredits } from "./trade";
import { buildSeatLeaveCommand } from "./travelSeatsOrders";
import { asRow, listOf, numberIn, OPERATIONS_FEED, said, UNKNOWN, type Row } from "./worldFeeds";

export { OPERATIONS_FEED };
export const PARTY_FEED = "party";
export const HOME_FEED = "home";

/** A button with the command that it sends. */
export interface Act extends GateButton {
  readonly label: string;
  /** Null while the button is off. */
  readonly command: string | null;
}

export function actOf(label: string, gate: GateButton, command: string | null): Act {
  if (gate.disabled) return { ...gate, label, command: null };
  if (command === null) return offAct(label, "The server did not say which one it is.");
  return { ...gate, label, command };
}

export const offAct = (label: string, reason: string): Act => ({
  offered: true,
  disabled: true,
  reason,
  label,
  command: null,
});

/** One that has no gate: the server answers it. */
export const freeAct = (label: string, command: string | null): Act =>
  actOf(label, { offered: true, disabled: false, reason: null }, command);

/** Why buttons are off, each reason once, after the names of its buttons. */
export function whyOff(acts: readonly Act[]): string[] {
  const buttons = new Map<string, Set<string>>();
  for (const { offered, disabled, reason, label } of acts) {
    if (offered && disabled && reason) buttons.set(reason, (buttons.get(reason) ?? new Set()).add(label));
  }
  return [...buttons].map(([reason, labels]) => `${[...labels].join(", ")}: ${reason}`);
}

/** Under a list of which the server could not read every record. */
export const unreadLine = (list: unknown): string =>
  asRow(list)["record_unreadable"] === true ? "A record cannot be read, so there can be more." : "";

/** What stands for a list without rows. A record that cannot be read may be one of them. */
export function noRowsLine(list: unknown, empty: string): string {
  if (listOf(list) === null) return "What is in this list is unknown.";
  return unreadLine(list) ? "" : empty;
}

// ---- Parties ------------------------------------------------------------------------------------

/** A person's name. The game no longer has everybody whom a party or a home names. */
const nameOf = (person: unknown): string => said(asRow(person)["name"], "somebody who has left the game");
const idOf = (person: unknown): string => said(asRow(person)["id"]);

/** How long an invitation stands. */
function runsOut(row: Row, frame: Row): string {
  const [at, now] = [numberIn(row["expires_utc"]), numberIn(frame["now_utc"])];
  if (at === null || now === null) return `runs out: ${UNKNOWN}`;
  return at > now ? `runs out in ${fmtDuration(at - now)}` : "has run out";
}

export interface InvitationCard {
  title: string;
  detail: string;
  acts: Act[];
}

export function invitationCards(invitations: unknown, frame: Row): InvitationCard[] {
  return (listOf(invitations) ?? []).map((row) => {
    const party = asRow(row["party"]);
    const id = said(party["id"]);
    return {
      title: `#${id} ${said(party["name"])}`,
      detail: `Invited by ${nameOf(row["from"])}, ${runsOut(row, frame)}`,
      acts: [
        actOf("Accept", gateButton(row, "can_accept"), buildPartyAcceptCommand(id)),
        actOf("Decline", gateButton(row, "can_decline"), buildPartyDeclineCommand(id)),
      ],
    };
  });
}

export interface PartyPerson {
  id: string;
  name: string;
  /** The role of a member, "" without one. For somebody invited, when that runs out. */
  note: string;
  /** Takes them out of the party, or takes the invitation back. */
  out: Act;
}

export interface PartyCard {
  id: string;
  name: string;
  state: string;
  isLocked: boolean;
  leader: string;
  /** Null when the server did not say. */
  members: PartyPerson[] | null;
  invited: PartyPerson[] | null;
  invite: Act;
  setRole: Act;
  leave: Act;
  disband: Act;
  /** Why buttons of this party are off. */
  reasons: string[];
}

const STATES: Record<string, string> = { forming: "forming", locked: "locked to a job" };

export function partyCards(parties: unknown, frame: Row): PartyCard[] {
  return (listOf(parties) ?? []).map((row) => {
    const id = said(row["id"]);
    const state = said(row["state"]);
    const uninvite = gateButton(row, "can_uninvite");
    const people = (key: string, note: (who: Row) => string, out: (who: Row) => Act): PartyPerson[] | null =>
      listOf(row[key])?.map((who) => ({ id: idOf(who), name: nameOf(who), note: note(who), out: out(who) })) ?? null;
    const members = people(
      "members",
      (who) => said(who["role"]),
      (who) => actOf("Remove", gateButton(who, "can_kick"), buildPartyKickCommand(idOf(who), id)),
    );
    const invited = people(
      "invited",
      (who) => runsOut(who, frame),
      (who) => actOf("Uninvite", uninvite, buildPartyUninviteCommand(idOf(who), id)),
    );
    // The number makes the command, and the box beside the button names whom.
    const known = buildPartyLeaveCommand(id);
    const invite = actOf("Invite", gateButton(row, "can_invite"), known);
    const setRole = actOf("Set Role", gateButton(row, "can_set_role"), known);
    const leave = actOf("Leave", gateButton(row, "can_leave"), known);
    const disband = actOf("Disband", gateButton(row, "can_disband"), buildPartyDisbandCommand(id));
    const outs = [...(members ?? []), ...(invited ?? [])].map((who) => who.out);
    return {
      id,
      name: said(row["name"]),
      state: STATES[state] ?? state,
      isLocked: state === "locked",
      leader: nameOf(row["leader"]),
      members,
      invited,
      invite,
      setRole,
      leave,
      disband,
      reasons: whyOff([leave, disband, invite, setRole, ...outs]),
    };
  });
}

export const LEAVE_PARTY = "leaves the party";
export const DISBAND_PARTY = "disbands the party for good";
export const removeNames = (who: PartyPerson): string => `removes ${who.name} from the party`;

/** The button that makes a party. Its gate is in the header. */
export const createParty = (frame: Row): GateButton => gateButton(frame, "can_create");

/** When every invitation in an answer runs out. */
export const invitationTimes = (parties: unknown, invitations: unknown): { expiresUtc: number | null }[] =>
  [...(listOf(parties) ?? []).flatMap((party) => listOf(party["invited"]) ?? []), ...(listOf(invitations) ?? [])].map(
    (row) => ({ expiresUtc: numberIn(row["expires_utc"]) }),
  );

/** The words of a box that the feed shows once the server has taken them. */
export const createdParties = (name: string, parties: unknown): string[] =>
  (listOf(parties) ?? []).filter((party) => said(party["name"]) === name).map((party) => said(party["id"]));

const sameSomebody = (person: Row, typed: string): boolean =>
  idOf(person) === typed || nameOf(person).toLowerCase() === typed.toLowerCase();

/** `words` is the number of a party or of a home, and whom somebody typed. */
function namedIn(words: string, list: unknown, id: string, people: string): string[] {
  const at = words.indexOf(" ");
  const found = (listOf(list) ?? []).find((row) => said(row[id]) === words.slice(0, at));
  return (listOf(found?.[people]) ?? []).filter((who) => sameSomebody(who, words.slice(at + 1))).map(idOf);
}

/** `words` is what `+party/invite` got: the party's number and whom. */
export const invitedPeople = (words: string, parties: unknown): string[] => namedIn(words, parties, "id", "invited");

/** `words` is what `+party/role` got: the party's number, whom, `=` and the role. */
export function givenRoles(words: string, parties: unknown): string[] {
  const [at, is] = [words.indexOf(" "), words.indexOf("=")];
  const party = (listOf(parties) ?? []).find((row) => said(row["id"]) === words.slice(0, at));
  return (listOf(party?.["members"]) ?? [])
    .filter((who) => sameSomebody(who, words.slice(at + 1, is)) && said(who["role"]) === words.slice(is + 1))
    .map(idOf);
}

// ---- Homes --------------------------------------------------------------------------------------

export interface HomeCard {
  id: string;
  property: string;
  status: string;
  lines: string[];
  /** Empty while the home is under review: the server tells nothing of it then. */
  guestsLine: string;
  guests: { name: string; sendAway: Act }[];
  /** Null while the home is under review, as `leave` is. The box beside it names whom. */
  admit: Act | null;
  leave: Act | null;
  /** What moving out does, for its second press. */
  leaveNames: string;
  /** Why buttons of this home are off. */
  reasons: string[];
}

/** Who carries the home, as `+home` says it. The amount and the date of a rent are in `port.finance`. */
function fundingLine(value: unknown): string {
  const funding = asRow(value);
  const number = (key: string): string => (funding[key] === null ? "none yet" : `#${said(funding[key])}`);
  switch (funding["kind"]) {
    case "exact":
      return `Funding: exact, contract ${number("contract_id")}, rent obligation ${number("obligation_id")}`;
    case "abstract":
      return `Funding: abstract, ${said(funding["standing"])}`;
    default:
      return `Funding: ${UNKNOWN}`;
  }
}

function inspectionLine(value: unknown): string {
  if (value === null) return "";
  const term = asRow(value);
  if (Object.keys(term).length === 0) return `Inspection: ${UNKNOWN}`;
  return `Inspection: ${said(asRow(term["who"])["name"], "somebody who is gone")} (${said(term["when"]).replaceAll("_", " ")})`;
}

export function homeCards(homes: unknown): HomeCard[] {
  return (listOf(homes) ?? []).map((row) => {
    const [id, property] = [said(row["tenancy_id"]), said(row["property"])];
    if (row["is_under_review"] === true) {
      const review = "Staff have to repair the records of this home. Until then only they get in, and no rent is taken.";
      return {
        id, property, status: "under review", lines: [review],
        guestsLine: "", guests: [], admit: null, leave: null, leaveNames: "", reasons: [],
      };
    }
    const guests = listOf(row["guests"])?.map((who) => ({
      name: nameOf(who),
      sendAway: freeAct("Send Away", buildGuestRemoveCommand(idOf(who), id)),
    }));
    const known = buildHomeLeaveCommand(id);
    const admit = actOf("Admit", gateButton(row, "can_admit_guest"), known);
    const endsIt = row["leaving_ends_it_for_all"];
    // Nobody gives up what they were not told of (Q-53-7).
    const leave =
      typeof endsIt === "boolean"
        ? freeAct("Move Out", known)
        : offAct("Move Out", "The server did not say whether it ends the home for everybody.");
    const tenants = listOf(row["tenants"])?.map(nameOf).join(", ") ?? UNKNOWN;
    const asked = row["is_with_staff"];
    const lines = [
      `Tenants: ${tenants}`,
      fundingLine(row["funding"]),
      inspectionLine(row["inspection"]),
      asked === true
        ? "Staff were asked to decide. Nothing else will happen on its own."
        : asked === false
          ? ""
          : `Whether staff were asked to decide: ${UNKNOWN}`,
    ];
    return {
      id,
      property,
      status: said(row["status"]).replaceAll("_", " "),
      lines: lines.filter((line) => line !== ""),
      guestsLine: guests ? `Guests: ${guests.length} of ${said(row["max_guests"])}` : `Guests: ${UNKNOWN}`,
      guests: guests ?? [],
      admit,
      leave,
      leaveNames: `moves you out of ${property} (#${id}) for good${endsIt === true ? " and ends the home for everybody" : ""}`,
      reasons: whyOff([admit, leave, ...(guests ?? []).map((guest) => guest.sendAway)]),
    };
  });
}

/** The places that let the player in. The server says nothing more of them. */
export const guestPlaces = (places: unknown): string[] => (listOf(places) ?? []).map((row) => said(row["property"]));

/** `words` is the home's number and whom the player let in. */
export const admittedGuests = (words: string, homes: unknown): string[] =>
  namedIn(words, homes, "tenancy_id", "guests");

// ---- Fields -------------------------------------------------------------------------------------

export interface VoidCard {
  lines: string[];
  act: Act;
}

const signed = (delta: unknown): string =>
  typeof delta === "number" ? (delta > 0 ? `+${delta}` : String(delta)) : UNKNOWN;

/** What a void would cancel. */
export function voidCard(offer: Row): VoidCard {
  const changes = listOf(offer["changes"]);
  const count = said(offer["change_count"]);
  const own = (changes ?? []).map((change) => {
    const effects = listOf(change["effects"])?.map(
      (effect) => `${said(effect["faction_name"], "a faction that hides itself")} ${signed(effect["delta"])}`,
    );
    const what = effects?.join(", ") ?? UNKNOWN;
    return `Field #${said(change["ordinal"])} on ${said(change["port_name"])}, party ${said(change["party"])}: ${what}`;
  });
  return {
    lines: [
      `Your party fired on a friend. A void cancels ${count} ${count === "1" ? "change" : "changes"} of standing. Yours:`,
      ...(changes === null ? [UNKNOWN] : own),
      "Your next command ends this offer, whatever it is.",
    ],
    act: actOf("Void Friendly Fire", gateButton(offer, "can_void"), buildFieldVoidCommand()),
  };
}

export interface FieldParty {
  letter: string;
  /** What the reader's own party holds it for. */
  mark: string;
  tone: "hostile" | "friendly" | "";
  acts: Act[];
}

export interface FieldCard {
  title: string;
  detail: string;
  units: string[];
  /** The others, for the leader of a party. Null for its pilots and crew, who mark nobody. */
  parties: FieldParty[] | null;
  /** What stands for the parties where there are none. */
  partiesLine: string;
  reasons: string[];
}

const MARKS = [
  ["Hostile", "hostile"],
  ["Friendly", "friendly"],
  ["Clear Mark", "clear"],
] as const;

/** On the marks of the parties while their list is not the last word. */
export const FIELD_OLD = "This list may be out of date, and the letters go with the field.";

function fieldParty(row: Row, field: Row, old: boolean): FieldParty {
  const letter = said(row["party"]);
  const mark = said(row["mark"], "no mark");
  const gate = gateButton(row, "can_mark");
  // With this, a cleared mark is hostile again.
  const stance = row["is_hostile_by_stance"] === true ? ", which an organization of yours declared" : "";
  return {
    letter,
    mark: `${mark}${stance}`,
    tone: mark === "hostile" || mark === "friendly" ? mark : "",
    acts: MARKS.map(([label, word]) =>
      old && !gate.disabled
        ? offAct(label, FIELD_OLD)
        : actOf(label, gate, buildFieldMarkPartyCommand(field["site"], field["ordinal"], letter, word)),
    ),
  };
}

function fieldUnit(row: Row): string {
  const notes = [
    row["is_pilot"] === true ? "you fly it" : "",
    row["is_aboard"] === true ? "you are aboard" : "",
    row["arrived"] === false ? "still on the way" : row["arrived"] === true ? "" : `arrived: ${UNKNOWN}`,
  ].filter((note) => note !== "");
  return `${said(row["unit_name"])}${notes.length > 0 ? ` (${notes.join(", ")})` : ""}`;
}

export function fieldCards(fields: SectionView): FieldCard[] {
  if (fields.state !== "data") return [];
  return (listOf(fields.data) ?? []).map((row) => {
    const others =
      listOf(row["parties"])?.filter((party) => party["is_own"] !== true).map((party) => fieldParty(party, row, fields.old)) ?? null;
    return {
      title: `Field #${said(row["ordinal"])} is open on ${said(row["port_name"])}`,
      detail: `Your party is ${said(row["party"])}; ${said(row["party_count"])} parties are on the ground.`,
      units: listOf(row["party_units"])?.map(fieldUnit) ?? [`Units of your party: ${UNKNOWN}`],
      parties: others,
      partiesLine:
        row["parties"] === null
          ? "The leader of your party marks the others."
          : others === null
            ? `The other parties: ${UNKNOWN}`
            : others.length === 0
              ? "No other party is on the ground."
              : "",
      reasons: whyOff((others ?? []).flatMap((party) => party.acts)),
    };
  });
}

/** The fields that are open, whoever is in them. */
export const openFieldNames = (fields: unknown): string[] =>
  (listOf(fields) ?? []).map((row) => `${said(row["port_name"])} (field #${said(row["ordinal"])})`);

/** The field that is open at the site where the ship stands, by `open_fields`: the server's own words for it, and short ones. Or null. */
export function fieldHere(fields: SectionView): { line: string; short: string } | null {
  if (fields.state !== "data") return null;
  const here = said(fields.frame["aboard_docked_port_name"]);
  const row = here ? listOf(fields.data)?.find((one) => one["port_name"] === here) : undefined;
  const short = `Field ${said(row?.["ordinal"])}`;
  return row ? { short: `${short} is open`, line: `${short} is being fought on ${here}. Surface work there waits until it settles.` } : null;
}

/** Inside a field the server refuses both. */
export const IN_FIELD = "This opens a field, and you are in one: mark a party of it, and fire from your cockpit.";
export const FIELD_UNKNOWN = "It is not known whether you are in a field, and this opens one.";

/** Why no contact can be marked or fired on from the window, or null. Both open a field. */
export function noContactAct(fields: SectionView): string | null {
  if (fields.state !== "data" || fields.old) return FIELD_UNKNOWN;
  const rows = listOf(fields.data);
  if (rows !== null && rows.length > 0) return IN_FIELD;
  return rows === null || unreadLine(fields.data) ? FIELD_UNKNOWN : null;
}

// ---- Rigs ---------------------------------------------------------------------------------------

/** Kilograms as tonnes. */
const tonnes = (kg: number): string => String(Math.round(kg / 10) / 100);

/** The design `tacsim.unit.tv_escort` as "Escort". */
function design(row: Row): string {
  const word = said(row["unit"]).replace(/^.*\./, "").replace(/^tv_/, "").replaceAll("_", " ");
  return word.charAt(0).toUpperCase() + word.slice(1);
}

export interface RigCard {
  title: string;
  charge: string;
  lease: string;
  tone: "good" | "late" | "over" | "";
  detail: string;
  acts: Act[];
  handBack: Act;
  /** What the return does, for its second press. */
  handBackNames: string;
  /** Signs for the rights that Occator lends with the rig. Not offered once that is done. */
  sign: Act;
  signNames: string;
  reasons: string[];
}

/** Where the lease stands, in the order in which `+tv` says it. */
function leaseOf(row: Row): Pick<RigCard, "lease" | "tone"> {
  if (row["standing"] === "title") return { lease: "yours by title, no lease", tone: "good" };
  if (row["lease_ended"] === true) return { lease: "its lease has ended: hand it back", tone: "over" };
  if (row["status"] === "forfeit") return { lease: "its deposit is forfeit: hand it back", tone: "over" };
  if (row["past_term"] === true) {
    return { lease: `past its term: you owe ${said(row["owed_text"])} at your next lease or return`, tone: "late" };
  }
  const left = numberIn(row["remaining_term_ic_secs"]);
  const known = row["past_term"] === false && row["lease_ended"] === false && left !== null;
  return known ? { lease: `leased for ${fmtDuration(left)} more (IC)`, tone: "good" } : { lease: `lease: ${UNKNOWN}`, tone: "" };
}

/** Why a lease or a return is off while `settles` is null. */
const UNSETTLED = "It is not known what Occator takes first for rigs past their term.";
/** The same from the end of a term until the list has been read again. */
const TERM_ENDED = "The term of a rig has ended since this list was read.";

/** The name of a rig in a sentence. */
function rigName(row: Row): string {
  const slot = numberIn(row["slot"]);
  return slot === null ? said(row["mark"]) : `rig ${slot} (${said(row["mark"])})`;
}

/**
 * What a lease and a return settle before anything else, in words: what the player owes for each of their rigs past its
 * term. Null when the list does not tell all of it. No sum: for a rig that the account cannot pay for, Occator takes the
 * deposit and nothing from the account.
 */
function settles(rigs: unknown): string | null {
  const rows = listOf(rigs);
  if (rows === null || asRow(rigs)["truncated"] === true || unreadLine(rigs)) return null;
  // Null is the word for a rig that is held by title.
  const late = rows.filter((row) => row["past_term"] !== false && row["past_term"] !== null);
  if (late.some((row) => row["past_term"] !== true || typeof row["owed_text"] !== "string")) return null;
  const each = late.map((row) => `${said(row["owed_text"])} for ${rigName(row)}`).join(", ");
  return late.length === 0
    ? ""
    : ` First Occator takes what you owe for rigs past their term: ${each}. It keeps the deposit of each that your account cannot pay for.`;
}

/**
 * When the next term of each rig ends, by the player's own clock. For one that is past its term the sum grows then. A
 * lease that is over and a rig that is held by title have none.
 */
export const rigTermTimes = (rigs: unknown, frame: Row): { expiresUtc: number | null }[] =>
  (listOf(rigs) ?? [])
    .filter((row) => typeof row["past_term"] === "boolean" && row["lease_ended"] !== true && row["status"] === "active")
    .map((row) => {
      const [ends, due, since, paid] = [row["term_ends_ic"], row["terms_due"], row["leased_at_ic"], row["terms_paid"]].map(numberIn);
      const [nowIc, nowUtc] = [numberIn(frame["now_ic"]), numberIn(frame["now_utc"])];
      if (ends == null || due == null || nowIc === null || nowUtc === null) return { expiresUtc: null };
      if (due > 0 && (since == null || !paid)) return { expiresUtc: null };
      const next = due > 0 ? ends + (due * (ends - since!)) / paid! : ends;
      return { expiresUtc: nowUtc + (next - nowIc) / icRate() };
    });

/** What a return comes to, or null when the server did not say all of it. */
function returnNames(rig: string, value: unknown): string | null {
  const terms = asRow(value);
  const debt = numberIn(terms["debt_minor"]);
  if (typeof terms["is_write_off"] !== "boolean" || terms["restoration_minor"] === undefined || debt === null) return null;
  const owes = debt > 0 ? ` You still owe ${said(terms["debt_text"])}.` : "";
  const act = `hands ${rig} back to Occator.`;
  if (terms["is_write_off"]) return `${act} It is a wreck and will not come back: Occator keeps the deposit.${owes}`;
  if (terms["restoration_minor"] === null) return `${act} It is past repair: Occator keeps the deposit.${owes}`;
  if (typeof terms["deposit_released_text"] !== "string") return null;
  const damage = terms["restoration_minor"] === 0 ? "" : ` Its damage costs ${said(terms["restoration_text"])}.`;
  return `${act}${damage} ${terms["deposit_released_text"]} of the deposit comes back.${owes}`;
}

/** Whether `+tv/<slot>` can name another rig than `row`'s. */
function sharesNumber(rigs: unknown, row: Row): boolean {
  const isOther = (it: Row): boolean => it["slot"] === row["slot"] && it["tv_id"] !== row["tv_id"];
  const slots = listOf(asRow(asRow(rigs)["bay"])["slots"]) ?? [];
  // A lease that is over has no number any more.
  const rows = (listOf(rigs) ?? []).filter((it) => it["is_reached_by_tv"] !== null);
  return rows.some(isOther) || slots.some((it) => it["holder"] !== "empty" && isOther(it));
}

/** The rights that Occator lends with a rig, "" when there are none. The terminal and Unity say it in the same words. */
export function loansLine(row: Row): string {
  if (row["loans"] === null) return "";
  const loans = listOf(row["loans"]);
  if (loans === null) return `loans: ${UNKNOWN}`;
  const each = loans.map((loan) => {
    const right = said(loan["capability"]).replace(/^unit\./, "").replaceAll("_", " ");
    const allowed = loan["is_allowed"];
    if (allowed === false) return `${right} (not in force)`;
    if (allowed !== true) return `${right} (in force: ${UNKNOWN})`;
    return loan["is_delegable"] === true ? `${right} (you can lend it on)` : right;
  });
  return each.length > 0 ? `loans: ${each.join(", ")}` : "";
}

/** With `termEnded` the term of a rig has ended since, and nobody can agree to what the list says. */
export function rigCards(rigs: unknown, termEnded = false): RigCard[] {
  const first = termEnded ? null : settles(rigs);
  return (listOf(rigs) ?? []).map((row) => {
    const slot = numberIn(row["slot"]);
    const mark = said(row["mark"]);
    const rig = rigName(row);
    const numbered = (command: (slot: number) => string | null): string | null => (slot === null ? null : command(slot));
    const cab = row["cab"] === null ? null : asRow(row["cab"]);
    const inside = cab?.["is_inside"];
    const board = cab && actOf("Board Cab", gateButton(cab, "can_board"), numbered((n) => buildTvBoardCommand(n, true)));
    const leave = cab && actOf("Leave Cab", gateButton(cab, "can_leave"), numbered((n) => buildTvBoardCommand(n, false)));
    const reached = row["is_reached_by_tv"];
    const away = `The command +tv/${said(row["slot"])} does not reach this rig now, only the rig that you fly or those of the ship that you command.`;
    const works = (label: string, command: (slot: number) => string | null, whyNot: string | null = away): Act[] => {
      if (reached === null) return [];
      if (reached === undefined) return [offAct(label, "The server did not say whether you can.")];
      if (reached === false && whyNot !== null) return [offAct(label, whyNot)];
      return [freeAct(label, numbered(command))];
    };
    // A lessee aboard clears their own plan without the helm, so the server answers it unless the number is another rig's.
    const taken = sharesNumber(rigs, row) ? `Another rig has its number (${said(row["slot"])}) now.` : null;
    const acts = [
      ...(board && inside !== true ? [board] : []),
      ...(leave && inside !== false ? [leave] : []),
      ...works("Posture: Return", (n) => buildTvPostureCommand(n, "return")),
      ...works("Posture: Guard", (n) => buildTvPostureCommand(n, "guard")),
      ...works("Posture: Hold", (n) => buildTvPostureCommand(n, "hold")),
      ...works("Clear Plan", buildTvPlanClearCommand, taken),
    ];
    const names = returnNames(rig, row["return_terms"]);
    const gate = gateButton(row, "can_return");
    // Nobody gives up what they were not told of (Q-53-7).
    const handBack =
      !gate.disabled && (names === null || first === null)
        ? offAct("Hand Back", names === null ? "The server did not say what the return costs." : termEnded ? TERM_ENDED : UNSETTLED)
        : actOf("Hand Back", gate, numbered(buildTvReturnCommand));
    const [load, room] = [row["hopper_kg"], row["hopper_capacity_kg"]].map(numberIn);
    const detail = [
      row["where"] === null ? "" : said(asRow(row["where"])["text"]),
      row["hopper_kg"] === null
        ? ""
        : `hopper ${load == null || room == null ? UNKNOWN : `${tonnes(load)} of ${tonnes(room)} t`}`,
      row["queued_unload"] === true ? "it empties into the hold as soon as there is room" : "",
      row["posture"] === null ? "" : `posture: ${said(row["posture"])}`,
      loansLine(row),
    ];
    const sign = actOf("Sign Loans", gateButton(row, "can_sign_loans"), numbered(buildTvSignLoansCommand));
    return {
      title: `${slot === null ? "Rig" : `Rig ${slot}`}: ${mark}, of the ${said(row["hull_name"])}`,
      charge: row["charge_pct"] === null ? "" : `${said(row["charge_pct"])}% charge`,
      ...leaseOf(row),
      detail: detail.filter((part) => part !== "").join(" · "),
      acts: acts.filter((act) => act.offered),
      handBack,
      handBackNames: names === null ? "" : names + (first ?? ""),
      sign,
      signNames: `signs for the equipment loans of ${rig}`,
      reasons: whyOff([...acts, sign, handBack]),
    };
  });
}

/** The slots of the bay that `+tv` reads, or why it reads none. */
export function bayLine(rigs: unknown): string {
  const { bay, bay_blocked_text: why } = asRow(rigs);
  if (bay === undefined) return `The bay: ${UNKNOWN}`;
  if (bay === null) return said(why, "There is no bay here.");
  const slots = listOf(asRow(bay)["slots"])?.map((slot) => {
    const holder = slot["holder"];
    const mark = said(slot["mark"]);
    const has =
      holder === "empty"
        ? "empty"
        : holder === "own"
          ? `${mark}, yours`
          : holder === "unlisted"
            ? `${mark}, in no lease that can be read`
            : holder === "other"
              ? `${mark}, somebody else's`
              : UNKNOWN;
    return `${said(slot["slot"])} ${has}`;
  });
  return `The bay of the ${said(asRow(bay)["hull_name"])}: ${slots?.join("; ") ?? UNKNOWN}.`;
}

export interface LeaseOffer {
  title: string;
  price: string;
  lease: Act;
  /** What the lease costs, for its second press. */
  names: string;
}

export function leaseOffers(rigs: unknown, termEnded = false): LeaseOffer[] | null {
  const first = termEnded ? null : settles(rigs);
  return (
    listOf(asRow(rigs)["lease_offers"])?.map((row) => {
      const [fee, deposit, days] = [row["fee_minor"], row["deposit_minor"], row["term_ic_days"]].map(numberIn);
      const word = row["design"];
      const told = fee != null && deposit != null && days != null && word !== undefined;
      const price = `${said(row["fee_text"])} for ${said(row["term_ic_days"])} IC days, and ${said(row["deposit_text"])} held as a deposit`;
      const gate = gateButton(row, "can_lease");
      return {
        title: design(row),
        price,
        // Nobody pays what they were not told (Q-53-7).
        lease:
          !gate.disabled && (!told || first === null)
            ? offAct("Lease", !told ? "The server did not say how much it is." : termEnded ? TERM_ENDED : UNSETTLED)
            : actOf("Lease", gate, buildTvLeaseCommand(typeof word === "string" ? word : null)),
        names: told && first !== null ? `takes ${formatMinorCredits(fee + deposit)}: ${price}.${first}` : "",
      };
    }) ?? null
  );
}

/** Turns the soundings of other rigs off or on. */
export function quietAct(rigs: unknown): Act {
  const quiet = asRow(rigs)["quiet_soundings"];
  const label = quiet === true ? "Hear Soundings" : "Mute Soundings";
  return typeof quiet === "boolean"
    ? freeAct(label, buildTvQuietCommand(!quiet))
    : offAct(label, "The server did not say whether they are off.");
}

// ---- Billets ------------------------------------------------------------------------------------

export interface BilletCard {
  title: string;
  detail: string;
  isFocused: boolean;
  acts: Act[];
  /** Ends the player's control, so it asks twice. */
  giveUp: Act | null;
  /** What it gives up, for its second press. */
  giveUpNames: string;
  reasons: string[];
}

/** What somebody gives up who leaves a seat: nobody can accept that one again. `at` is its unit and its station. */
export const givesUpSeat = (at: string): string => `gives up your seat at ${at} for good`;

export function billetCards(stations: unknown): BilletCard[] {
  return (listOf(stations) ?? []).map((row) => {
    const [unit, station] = [said(row["unit_id"]), said(row["station"])];
    const at = (verb: string): string | null => buildStationCommand(verb, unit, station);
    const focused = row["is_focused"];
    // The seat of a crew member whom the player directs. Its three gates are false.
    const directs = row["directs_id"];
    const seat = directs !== null && directs !== undefined;
    const title = `${said(row["unit_name"])} · ${station}`;
    const acts = seat
      ? []
      : [
          focused === true
            ? freeAct("Release Focus", "+focus/release")
            : actOf("Take Control", gateButton(row, "can_focus"), at("+focus")),
          // The server knows both only for the station that the player drives.
          ...(focused === false ? [] : [actOf("Request Handoff", gateButton(row, "can_handoff"), at("@station/handoff"))]),
        ];
    let giveUp: Act | null = null;
    if (seat) giveUp = freeAct("Leave Seat", buildSeatLeaveCommand());
    else if (focused !== false) giveUp = actOf("Give Up Control", gateButton(row, "can_release"), at("@station/release"));
    return {
      title,
      detail: seat ? `You direct ${said(row["directs_name"])}` : `Role: ${said(row["role"], "the unit has no such station")}`,
      isFocused: focused === true,
      acts: acts.filter((act) => act.offered),
      giveUp: giveUp?.offered ? giveUp : null,
      giveUpNames: seat ? givesUpSeat(title) : "gives up your control of the station",
      reasons: whyOff(giveUp ? [...acts, giveUp] : acts),
    };
  });
}
